namespace Kf.CircuitDesigner.Core.Domain.Tracks;

public enum TravelDirection
{
    Counterclockwise = 0,
    Clockwise = 1
}

public enum BankingMode
{
    Off = 0,
    VisualOnly = 1,
    Physical = 2
}

public enum TrackSide
{
    Left = 0,
    Right = 1,
    Both = 2
}

public enum SurfaceMaterial
{
    Asphalt = 0,
    Kerb = 1,
    Concrete = 2,
    Gravel = 3,
    Grass = 4
}

public enum DriverStrategy
{
    Safe = 0,
    Balanced = 1,
    Push = 2,
    Limit = 3
}

public enum WorkspaceMode
{
    Paddock = 0,
    Design = 1,
    HotlapLab = 2,
    RaceMode = 3
}
