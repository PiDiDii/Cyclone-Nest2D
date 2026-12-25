using System.Text.Json;

namespace CycloneNest2D.UI;

/// <summary>Start is a fraction of the original path length, independent of direction.</summary>
public sealed record CamPathEdit(string Id, double Start, bool Reversed,
    IReadOnlyList<CamJoint>? Joints = null, CamLead? LeadIn = null, CamLead? LeadOut = null,
    bool OrderLocked = false, bool StartLocked = false);

public sealed record CamJoint(double Fraction, double Width);
public enum CamLeadKind { Straight, Arc }
public sealed record CamLead(CamLeadKind Kind, double Length, double Angle, double Radius);

/// <summary>Edits in machining order for one layout. Geometry remains in the nesting result.</summary>
public sealed record CamPlan(string LayoutKey, IReadOnlyList<CamPathEdit> Paths,
    IReadOnlyList<string>? SharedEdges = null, double Kerf = 0);

internal static class CamPlanStorage
{
    private static readonly JsonSerializerOptions Options = new()
    {
        RespectRequiredConstructorParameters = true,
        AllowDuplicateProperties = false
    };

    public static JsonElement Write(IReadOnlyList<CamPlan>? plans)
    {
        if (plans is not { Count: > 0 }) return default;
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var plan in plans)
            if (!IsValid(plan) || !keys.Add(plan.LayoutKey))
                throw new InvalidDataException("Dữ liệu gia công không hợp lệ hoặc trùng mẫu. Hãy kiểm tra đường cắt trước khi lưu.");
        return JsonSerializer.SerializeToElement(plans, Options);
    }

    public static IReadOnlyList<CamPlan> Read(JsonElement data, List<string> problems)
    {
        if (data.ValueKind == JsonValueKind.Undefined) return [];
        if (data.ValueKind != JsonValueKind.Array)
        {
            problems.Add("Danh sách mẫu gia công bị lỗi. Hãy kiểm tra lại đường cắt trong tab Gia công.");
            return [];
        }

        // Reject the whole plan if any path is corrupt. A partial order or a duplicate
        // layout key could otherwise assign the wrong start or direction to a contour.
        var plans = new Dictionary<string, CamPlan?>(StringComparer.Ordinal);
        int skipped = 0;
        foreach (var element in data.EnumerateArray())
        {
            CamPlan? plan;
            try { plan = element.Deserialize<CamPlan>(Options); }
            catch (JsonException) { skipped++; continue; }
            if (plan == null || !IsValid(plan)) { skipped++; continue; }
            if (!plans.TryAdd(plan.LayoutKey, plan))
            {
                skipped += plans[plan.LayoutKey] == null ? 1 : 2;
                plans[plan.LayoutKey] = null;
            }
        }
        if (skipped > 0)
            problems.Add($"Đã bỏ qua {skipped} kế hoạch gia công lỗi hoặc trùng mẫu. Hãy kiểm tra lại đường cắt trong tab Gia công.");
        return plans.Values.OfType<CamPlan>().ToArray();
    }

    internal static bool IsValid(CamPlan plan)
    {
        if (plan == null || string.IsNullOrWhiteSpace(plan.LayoutKey) || plan.Paths is not { Count: > 0 }) return false;
        if (!double.IsFinite(plan.Kerf) || plan.Kerf < 0 ||
            plan.SharedEdges is { Count: > 0 } edges && (plan.Kerf > 0 ||
                edges.Any(string.IsNullOrWhiteSpace) || edges.Distinct().Count() != edges.Count)) return false;
        var ids = new HashSet<string>(StringComparer.Ordinal);
        return plan.Paths.All(edit => edit != null && !string.IsNullOrWhiteSpace(edit.Id) &&
            ids.Add(edit.Id) && edit.Start is >= 0 and <= 1 &&
            (edit.Joints == null || edit.Joints.Count <= CamTechnology.MaxJoints &&
                edit.Joints.All(j => j != null && j.Fraction is >= 0 and < 1 && j.Width > 0 && double.IsFinite(j.Width))) &&
            (edit.LeadIn == null || CamTechnology.IsValidLead(edit.LeadIn)) &&
            (edit.LeadOut == null || CamTechnology.IsValidLead(edit.LeadOut)));
    }
}
