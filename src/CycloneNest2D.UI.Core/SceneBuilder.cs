using CycloneNest2D.Core;

namespace CycloneNest2D.UI;

public sealed class SceneBuilder
{
    public PreviewScene Build(SheetResult? currentSheet, SheetDefinition? resultSheet, NestSettings settings,
        IReadOnlyDictionary<int, string>? invalidPlacements = null)
    {
        if (currentSheet == null || resultSheet == null)
            return PreviewScene.Empty(settings.ToSheet());

        return PreviewBuilder.Build(currentSheet, currentSheet.ToDefinition(resultSheet), invalidPlacements);
    }
}
