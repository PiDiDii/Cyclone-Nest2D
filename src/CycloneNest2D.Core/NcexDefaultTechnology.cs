namespace CycloneNest2D.Core;

/// <summary>The bundled reference is read without modifying its geometry or technology.</summary>
public static class NcexDefaultTechnology
{
    public static string ReferencePath(string applicationDirectory) =>
        Path.Combine(applicationDirectory, "Example", "File cong nghe.ncex");

    public static NcexTechnologyProfile Load(string referencePath) =>
        NcexTechnologyTemplate.Load(referencePath).Map(0, 1);
}
