using CycloneNest2D.UI;

namespace CycloneNest2D.Desktop;

internal readonly record struct CamStatistics(int Outer, int Holes, int Marks, int Joints, int Leads)
{
    internal static int CountLeads(CamPathEdit edit) =>
        (edit.LeadIn == null ? 0 : 1) + (edit.LeadOut == null ? 0 : 1);

    internal static CamStatistics From(CamEditor editor)
    {
        int outer = 0, holes = 0, marks = 0, joints = 0, leads = 0;
        foreach (var path in editor.Paths)
        {
            switch (path.Kind)
            {
                case CamPathKind.Hole: holes++; break;
                case CamPathKind.Mark: marks++; break;
                default: outer++; break;
            }
            var edit = editor.Edits[path.Id];
            joints += edit.Joints?.Count ?? 0;
            leads += CountLeads(edit);
        }
        return new(outer, holes, marks, joints, leads);
    }
}
