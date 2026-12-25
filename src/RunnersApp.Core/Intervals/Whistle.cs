namespace RunnersApp.Core.Intervals;

/// <summary>
/// Het fluitje tussen de blokken, uitgerekend in plaats van opgenomen: geen geluidsbestand om te
/// downloaden en dus ook geen rechten van een ander. Klinkt als een scheidsrechtersfluit: twee hoge
/// tonen met de triller van het balletje erin.
/// </summary>
public static class Whistle
{
    public const int SampleRate = 22_050;

    private const double Long = 0.8;
    private const double Short = 0.22;
    private const double Gap = 0.13;

    // Een keer uitrekenen: op een trage telefoon duurt dat merkbaar, en een fluitje moet op tijd zijn.
    private static readonly float[] Fast = Render(Long);
    private static readonly float[] Easy = Render(Short, Short);
    private static readonly float[] Done = Render(Short, Short, Long);

    /// <summary>
    /// Het signaal bij het begin van een blok, zodat je zonder kijken weet wat er komt: lang is
    /// tempo, twee keer kort is rustig, en drie keer (de laatste lang) is klaar.
    /// </summary>
    /// <param name="step">Het blok dat begint, of <c>null</c> als het schema klaar is.</param>
    public static float[] For(IntervalStep? step) => step?.Block.Kind switch
    {
        null => Done,
        BlockKind.Fast => Fast,
        _ => Easy,
    };

    private static float[] Render(params ReadOnlySpan<double> blasts)
    {
        var total = (blasts.Length - 1) * Gap;
        foreach (var blast in blasts)
        {
            total += blast;
        }

        var samples = new float[(int)(total * SampleRate)];
        var offset = 0;
        foreach (var blast in blasts)
        {
            var length = Math.Min((int)(blast * SampleRate), samples.Length - offset);
            Blow(samples.AsSpan(offset, length));
            offset += length + (int)(Gap * SampleRate);
        }

        return samples;
    }

    private static void Blow(Span<float> samples)
    {
        var random = new Random(1);
        double low = 0;
        double high = 0;
        for (var i = 0; i < samples.Length; i++)
        {
            var time = (double)i / SampleRate;
            var left = (double)(samples.Length - i) / SampleRate;
            var pea = Math.Sin(Math.Tau * 42 * time);

            // De toon komt van iets lager omhoog, zoals wanneer je begint te blazen.
            var pitch = 2_850 - (350 * Math.Exp(-time / 0.02)) + (110 * pea);
            low += Math.Tau * pitch / SampleRate;
            high += Math.Tau * pitch * 1.14 / SampleRate;

            // Zacht in- en uitblazen voorkomt tikken in de luidspreker.
            var breath = Math.Min(1, Math.Min(time / 0.012, left / 0.04));
            var tone = (0.58 * Math.Sin(low)) + (0.32 * Math.Sin(high)) + (0.1 * ((2 * random.NextDouble()) - 1));
            samples[i] = (float)(breath * (0.72 + (0.28 * pea)) * tone);
        }
    }
}
