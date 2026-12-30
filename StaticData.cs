namespace HollywoodCam;

/// <summary>
///     Game objects, so only to be touched once the game runs (the first use is in a raid). Holding them here keeps them alive.
/// </summary>
public static class StaticData
{
    public static readonly CustomAnimStrategy CustomAnimStrategy = new();
    public static readonly FirstPersonStrategy FpAnimStrategy = new();
}