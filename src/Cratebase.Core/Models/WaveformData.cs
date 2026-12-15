namespace Cratebase.Core.Models;

/// <summary>
/// Eine Spalte der Waveform-Anzeige: je ein normalisierter Pegel (0..1) pro Frequenzband
/// (Bass/Mitten/Höhen) statt eines einzelnen Amplitudenwerts – ergibt die "RGB-Waveform"
/// (rot=Bass, grün=Mitten, blau=Höhen), wie sie in gängiger DJ-Software üblich ist.
/// Kein echtes Spektrogramm (keine FFT) – drei einfache IIR-Filter (Tief-/Bandpass/Hochpass),
/// bewusst leichtgewichtig statt akademisch exakt.
/// </summary>
public readonly record struct WaveformColumn(float Low, float Mid, float High);

public enum WaveformOrigin { GeneratedRgb, TraktorStripe }
public sealed record WaveformRaster(int Width,int Height,byte[] Rgba);

public sealed class WaveformData
{
    public long DurationMs {get;init;}
    // Generated RGB columns are normalized for drawing; retain their physical
    // amplitude when a mixer needs to compare the levels of two recordings.
    public double LinearScale {get;init;}=1;
    public double EnergyStepMs {get;init;}
    public IReadOnlyList<float>? RmsEnvelope {get;init;}
    public IReadOnlyList<WaveformColumn> Columns { get; init; } = [];
    public WaveformRaster? Raster { get; init; }
    public WaveformOrigin Origin { get; init; }
    public bool HasData => Columns.Count>0 || Raster!=null;
}
