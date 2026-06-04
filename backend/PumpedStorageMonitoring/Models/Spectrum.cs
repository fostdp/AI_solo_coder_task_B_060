namespace PumpedStorageMonitoring.Models;

public class SpectrumData
{
    public List<double> Frequencies { get; set; } = new();
    public List<double> Amplitudes { get; set; } = new();
    public double DominantFrequency { get; set; }
    public double DominantAmplitude { get; set; }
}

public class WaveformData
{
    public List<DateTime> Timestamps { get; set; } = new();
    public List<double> Values { get; set; } = new();
    public double MinValue { get; set; }
    public double MaxValue { get; set; }
    public double AverageValue { get; set; }
}
