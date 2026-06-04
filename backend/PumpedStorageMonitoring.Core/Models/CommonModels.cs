namespace PumpedStorageMonitoring.Core.Models;

public class MeasurementData
{
    public long Id { get; set; }
    public int UnitId { get; set; }
    public int PointId { get; set; }
    public double Value { get; set; }
    public DateTime Timestamp { get; set; }
    public string Quality { get; set; } = "Good";
}

public class SpectrumData
{
    public double[] Frequencies { get; set; } = Array.Empty<double>();
    public double[] Amplitudes { get; set; } = Array.Empty<double>();
    public double SamplingRate { get; set; }
    public int SampleCount { get; set; }
}

public enum OperatingZone
{
    Shutdown = 0,
    LowLoad = 1,
    MidLoad = 2,
    HighLoad = 3,
    Pumping = 4
}

public enum TransitionType
{
    StartUp = 0,
    ShutDown = 1,
    LoadRejection = 2,
    PumpToTurbine = 3,
    TurbineToPump = 4
}
