using System.Collections.Concurrent;
using RunnersApp.Core.Tracks;

namespace RunnersApp.Core.Routes;

/// <summary>De kaartgegevens zijn niet op te halen, bijvoorbeeld zonder internet.</summary>
public sealed class MapServiceException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Een vierkant van de kaart (zoom 15, in Nederland ongeveer 750 meter) waarvan de paden in een keer opgehaald worden.</summary>
public readonly record struct PathTile(int X, int Y)
{
    private const double PerPixel = (1 << 15) / (double)WebMercator.TileSize;

    public (double West, double South, double East, double North) Bounds
    {
        get
        {
            var northWest = WebMercator.ToPoint(X / PerPixel, Y / PerPixel);
            var southEast = WebMercator.ToPoint((X + 1) / PerPixel, (Y + 1) / PerPixel);
            return (northWest.Longitude, southEast.Latitude, southEast.Longitude, northWest.Latitude);
        }
    }

    public static PathTile At(TrackPoint point)
    {
        var (x, y) = WebMercator.FromPoint(point);
        return new PathTile((int)Math.Floor(x * PerPixel), (int)Math.Floor(y * PerPixel));
    }
}

/// <summary>Soort weg of pad, op volgorde van voorkeur.</summary>
public enum PathKind
{
    Footpath,

    /// <summary>Een fietspad, of een onverhard pad door bos of veld.</summary>
    Cyclepath,

    /// <summary>Een straat of weg met auto's. Een stoep staat niet apart op de kaart.</summary>
    Street,

    /// <summary>Een doorgaande weg met druk verkeer.</summary>
    MainRoad,
}

/// <param name="Id">Uniek kenmerk: een stuk dat over de rand van een vierkant loopt, komt twee keer binnen.</param>
/// <param name="Kind">Soort weg of pad.</param>
/// <param name="Points">De lijn. Stukken sluiten alleen op hun uiteinden op elkaar aan, dus een viaduct is geen kruising.</param>
public sealed record PathSegment(string Id, PathKind Kind, IReadOnlyList<TrackPoint> Points);

/// <summary>Een plek op een weg of pad.</summary>
/// <param name="Position">De plek zelf.</param>
/// <param name="OffsetMeters">Hoe ver die van het gevraagde punt ligt.</param>
/// <param name="SegmentId">Het stuk weg of pad.</param>
/// <param name="AlongMeters">Afstand vanaf het begin van dat stuk.</param>
public sealed record PathPoint(TrackPoint Position, double OffsetMeters, string SegmentId, double AlongMeters);

/// <summary>
/// Wegen en paden als netwerk, met de prettigste weg tussen twee plekken (A*): zo kort mogelijk, maar
/// liever over een voetpad dan een fietspad, en liever over een fietspad dan een weg met auto's. Het
/// netwerk groeit tijdens het zoeken: een vierkant wordt pas opgehaald als de route er komt. Lukt dat
/// niet, dan gaat het zoeken door met wat er wel is.
/// </summary>
public sealed class PathNetwork(Func<PathTile, Task<IReadOnlyList<PathSegment>>> load)
{
    /// <summary>Wie uitgezoomd tikt, zit er al snel een eind naast.</summary>
    public const double SnapMeters = 250;

    private const double NearMeters = 50;

    /// <summary>Hangen er minder stukken aan elkaar, dan kom je er niet mee weg.</summary>
    private const int MinConnected = 25;

    /// <summary>Verder uit elkaar kost te veel ophalen; een punt ertussen helpt dan ook de route.</summary>
    public const double MaxLegMeters = 8_000;

    private const int MaxExtraTiles = 25;

    // Zoveel keer zo lang telt een meter mee, op volgorde van PathKind. Het laagste getal moet 1 zijn,
    // anders klopt de schatting van A* niet.
    private static readonly double[] Factors = [1, 1.25, 1.75, 2.5];

    private readonly Dictionary<PathTile, Task<IReadOnlyList<Edge>>> _tiles = [];
    private readonly Dictionary<string, Edge> _edges = [];
    private readonly Dictionary<Node, List<Edge>> _nodes = [];

    /// <summary>
    /// Zoekt de dichtstbijzijnde weg of het dichtstbijzijnde pad. Losse stukjes die nergens op aansluiten,
    /// zoals een pad op een binnenterrein, tellen alleen als er niets anders is.
    /// </summary>
    /// <exception cref="MapServiceException">De paden zijn niet op te halen.</exception>
    public async Task<PathPoint?> SnapAsync(TrackPoint point)
    {
        PathPoint? isolated = null;
        var failures = new ConcurrentDictionary<PathTile, MapServiceException>();
        foreach (var meters in new[] { NearMeters, SnapMeters })
        {
            var loaded = await Task.WhenAll(Around(point, meters).Select(tile => TryLoadAsync(tile, failures)));
            var candidates = loaded.SelectMany(edges => edges).Distinct()
                .Select(edge => (Edge: edge, Point: edge.Nearest(point)))
                .Where(c => c.Point.OffsetMeters <= meters)
                .OrderBy(c => c.Point.OffsetMeters)
                .ToList();
            foreach (var (edge, candidate) in candidates)
            {
                if (await IsConnectedAsync(edge, failures))
                {
                    return candidate;
                }

                isolated ??= candidate;
            }
        }

        return isolated ?? (failures.IsEmpty ? null : throw failures.Values.First());
    }

    /// <returns>De lijn van begin tot eind, of <c>null</c> als er geen verbinding is.</returns>
    /// <exception cref="MapServiceException">De paden zijn niet op te halen.</exception>
    public async Task<IReadOnlyList<TrackPoint>?> FindAsync(PathPoint from, PathPoint to)
    {
        if (Geo.Distance(from.Position, to.Position) > MaxLegMeters)
        {
            return null;
        }

        // Alles onderweg tegelijk ophalen scheelt wachten; wat de zoektocht verder nodig heeft, volgt vanzelf.
        var failures = new ConcurrentDictionary<PathTile, MapServiceException>();
        await Task.WhenAll(Between(from.Position, to.Position).Select(tile => TryLoadAsync(tile, failures)));

        var (first, last) = (_edges[from.SegmentId], _edges[to.SegmentId]);
        var reached = new Dictionary<Node, Step>();
        var settled = new HashSet<Node>();
        var queue = new PriorityQueue<Node, double>();
        Step? finish = null;
        if (first == last)
        {
            finish = new Step(first.Cost(from.AlongMeters, to.AlongMeters), first, from.AlongMeters, to.AlongMeters, null);
        }

        Reach(first.Start, new Step(first.Cost(from.AlongMeters, 0), first, from.AlongMeters, 0, null));
        Reach(first.End, new Step(first.Cost(from.AlongMeters, first.Length), first, from.AlongMeters, first.Length, null));
        var extraTiles = 0;
        while (queue.TryDequeue(out var node, out var estimate) && !(estimate >= finish?.Cost))
        {
            if (!settled.Add(node))
            {
                continue;
            }

            var cost = reached[node].Cost;
            if (node == last.Start)
            {
                Finish(new Step(cost + last.Cost(0, to.AlongMeters), last, 0, to.AlongMeters, node));
            }

            if (node == last.End)
            {
                Finish(new Step(cost + last.Cost(last.Length, to.AlongMeters), last, last.Length, to.AlongMeters, node));
            }

            var tile = PathTile.At(node.Point);
            if (_tiles.ContainsKey(tile) || extraTiles++ < MaxExtraTiles)
            {
                await TryLoadAsync(tile, failures);
            }

            foreach (var edge in _nodes[node])
            {
                if (edge.Start == node)
                {
                    Reach(edge.End, new Step(cost + edge.Cost(0, edge.Length), edge, 0, edge.Length, node));
                }

                if (edge.End == node)
                {
                    Reach(edge.Start, new Step(cost + edge.Cost(edge.Length, 0), edge, edge.Length, 0, node));
                }
            }
        }

        return finish is not null ? Line(finish) : failures.IsEmpty ? null : throw failures.Values.First();

        void Reach(Node node, Step step)
        {
            if (!reached.TryGetValue(node, out var known) || step.Cost < known.Cost)
            {
                reached[node] = step;
                queue.Enqueue(node, step.Cost + Geo.Distance(node.Point, to.Position));
            }
        }

        void Finish(Step step)
        {
            if (!(step.Cost >= finish?.Cost))
            {
                finish = step;
            }
        }

        List<TrackPoint> Line(Step end)
        {
            var steps = new Stack<Step>();
            for (var step = end; step is not null; step = step.Previous is { } previous ? reached[previous] : null)
            {
                steps.Push(step);
            }

            var line = new List<TrackPoint>();
            foreach (var step in steps)
            {
                line.AddRange(step.Edge.Cut(step.From, step.To).Skip(line.Count == 0 ? 0 : 1));
            }

            return line;
        }
    }

    private async Task<IReadOnlyList<Edge>> TryLoadAsync(PathTile tile, ConcurrentDictionary<PathTile, MapServiceException> failures)
    {
        if (failures.ContainsKey(tile))
        {
            return [];
        }

        try
        {
            return await LoadAsync(tile);
        }
        catch (MapServiceException e)
        {
            failures[tile] = e;
            return [];
        }
    }

    private Task<IReadOnlyList<Edge>> LoadAsync(PathTile tile)
    {
        if (!_tiles.TryGetValue(tile, out var task) || task.IsFaulted || task.IsCanceled)
        {
            _tiles[tile] = task = FetchAsync(tile);
        }

        return task;
    }

    private async Task<IReadOnlyList<Edge>> FetchAsync(PathTile tile)
    {
        var segments = await load(tile);

        // Vakken komen tegelijk binnen; in de browser op een enkele draad, in tests niet.
        lock (_edges)
        {
            return [.. segments.Where(s => s.Points.Count > 1).Select(Merge)];
        }
    }

    private Edge Merge(PathSegment segment)
    {
        if (!_edges.TryGetValue(segment.Id, out var edge))
        {
            edge = new Edge(segment);
            _edges.Add(segment.Id, edge);
            Connect(edge.Start, edge);
            if (edge.End != edge.Start)
            {
                Connect(edge.End, edge);
            }
        }

        return edge;
    }

    private void Connect(Node node, Edge edge)
    {
        if (!_nodes.TryGetValue(node, out var edges))
        {
            _nodes[node] = edges = [];
        }

        edges.Add(edge);
    }

    private async Task<bool> IsConnectedAsync(Edge edge, ConcurrentDictionary<PathTile, MapServiceException> failures)
    {
        var seen = new HashSet<Edge> { edge };
        var queue = new Queue<Edge>(seen);
        while (queue.TryDequeue(out var current))
        {
            foreach (var node in new[] { current.Start, current.End })
            {
                // Een stuk kan over de rand lopen van wat al is opgehaald.
                await TryLoadAsync(PathTile.At(node.Point), failures);
                foreach (var next in _nodes[node].Where(seen.Add))
                {
                    queue.Enqueue(next);
                }
            }

            if (seen.Count >= MinConnected)
            {
                return true;
            }
        }

        return false;
    }

    private static HashSet<PathTile> Around(TrackPoint point, double meters)
    {
        var latitude = meters / 111_195;
        var longitude = latitude / Math.Cos(double.DegreesToRadians(point.Latitude));
        return
        [
            PathTile.At(new TrackPoint(point.Latitude - latitude, point.Longitude - longitude)),
            PathTile.At(new TrackPoint(point.Latitude - latitude, point.Longitude + longitude)),
            PathTile.At(new TrackPoint(point.Latitude + latitude, point.Longitude - longitude)),
            PathTile.At(new TrackPoint(point.Latitude + latitude, point.Longitude + longitude)),
        ];
    }

    private static HashSet<PathTile> Between(TrackPoint from, TrackPoint to) =>
        [.. TrackEditing.Densify(new Track([from, to]), 200).Points.Select(PathTile.At)];

    /// <summary>Een uiteinde, afgerond op ongeveer een centimeter zodat gelijke plekken ook gelijk zijn.</summary>
    private readonly record struct Node(int Latitude, int Longitude)
    {
        public TrackPoint Point => new(Latitude / 1e7, Longitude / 1e7);

        public static Node At(TrackPoint point) => new((int)Math.Round(point.Latitude * 1e7), (int)Math.Round(point.Longitude * 1e7));
    }

    /// <summary>Een stap in de route: over een stuk weg, van en tot een afstand langs dat stuk.</summary>
    private sealed record Step(double Cost, Edge Edge, double From, double To, Node? Previous);

    private sealed class Edge
    {
        private readonly PathSegment _segment;
        private readonly double[] _along;

        public Edge(PathSegment segment)
        {
            _segment = segment;
            _along = new double[segment.Points.Count];
            for (var i = 1; i < _along.Length; i++)
            {
                _along[i] = _along[i - 1] + Geo.Distance(segment.Points[i - 1], segment.Points[i]);
            }

            (Start, End) = (Node.At(segment.Points[0]), Node.At(segment.Points[^1]));
        }

        public Node Start { get; }

        public Node End { get; }

        public double Length => _along[^1];

        public double Cost(double from, double to) => Math.Abs(to - from) * Factors[(int)_segment.Kind];

        public PathPoint Nearest(TrackPoint point)
        {
            var (index, part, meters) = (1, 0d, double.MaxValue);
            for (var i = 1; i < _along.Length; i++)
            {
                var (p, m) = TrackEditing.ToLine(point, _segment.Points[i - 1], _segment.Points[i]);
                if (m < meters)
                {
                    (index, part, meters) = (i, p, m);
                }
            }

            var along = double.Lerp(_along[index - 1], _along[index], part);
            return new PathPoint(PointAt(along), meters, _segment.Id, along);
        }

        /// <summary>De lijn tussen twee afstanden langs dit stuk, ook andersom.</summary>
        public List<TrackPoint> Cut(double from, double to)
        {
            var (low, high) = (Math.Min(from, to), Math.Max(from, to));
            List<TrackPoint> line = [PointAt(low), .. _segment.Points.Where((_, i) => _along[i] > low && _along[i] < high), PointAt(high)];
            if (from > to)
            {
                line.Reverse();
            }

            return line;
        }

        private TrackPoint PointAt(double meters)
        {
            var index = Math.Clamp(Array.FindIndex(_along, a => a >= meters), 1, _along.Length - 1);
            if (meters >= Length)
            {
                return _segment.Points[^1];
            }

            var (from, to) = (_segment.Points[index - 1], _segment.Points[index]);
            var length = _along[index] - _along[index - 1];
            var part = length <= 0 ? 0 : (meters - _along[index - 1]) / length;
            return new TrackPoint(double.Lerp(from.Latitude, to.Latitude, part), double.Lerp(from.Longitude, to.Longitude, part));
        }
    }
}
