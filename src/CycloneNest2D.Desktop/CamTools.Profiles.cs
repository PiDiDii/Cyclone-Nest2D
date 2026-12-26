using System.IO;
using System.Text.Json;
using System.Windows;
using CycloneNest2D.UI;

namespace CycloneNest2D.Desktop;

public partial class CamTools
{
    private System.Windows.Controls.TextBlock CurrentProfileStatus =>
        _editor?.Tool == CamTool.Leads ? LeadProfileStatus : ProfileStatus;

    // Presets populate form fields only. The editor still validates the active sheet on Apply.
    private sealed record Profile(int Count, double? Spacing, double Width, CamLead? Entry, CamLead? Exit, bool FindStart);
    private static readonly string ProfileFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Nesting2D", "cam-profiles.json");

    private static string ProfileKey(CamEditor editor) => FormattableString.Invariant(
        $"{editor.Tool}|{editor.Selected?.Kind}|{editor.Thickness:R}|{editor.Material.Trim().ToUpperInvariant()}");

    private static Dictionary<string, Profile> ReadProfiles() => !File.Exists(ProfileFile) ? [] :
        JsonSerializer.Deserialize<Dictionary<string, Profile>>(File.ReadAllText(ProfileFile))
            ?? throw new InvalidDataException("Không đọc được cấu hình gia công.");

    private void SaveProfile_Click(object sender, RoutedEventArgs e)
    {
        if (_editor == null) return;
        try
        {
            Profile profile;
            if (_editor.Tool == CamTool.Joints)
            {
                double width = Number(JointWidth);
                bool byCount = Distribution.SelectedIndex == 0;
                int count = byCount ? Integer(JointAmount) : 0;
                double? spacing = byCount ? null : Number(JointAmount);
                if (!(width > 1e-7) || (byCount ? count is < 1 or > CamTechnology.MaxJoints : !(spacing > 0)))
                    throw new InvalidDataException("Hãy kiểm tra bề rộng, số điểm hoặc bước tối đa.");
                profile = new(count, spacing, width, null, null, false);
            }
            else
            {
                var entry = ReadLead(EntryOn, EntryType, EntrySize, EntryAngle);
                var exit = ReadLead(ExitOn, ExitType, ExitSize, ExitAngle);
                if (entry == null && exit == null) throw new InvalidDataException("Chọn râu vào hoặc râu ra trước khi lưu.");
                profile = new(0, null, 0, entry, exit, AutoStart.IsChecked == true);
            }
            var profiles = ReadProfiles();
            profiles[ProfileKey(_editor)] = profile;
            ProjectStore.WriteAtomically(ProfileFile, tmp => File.WriteAllText(tmp, JsonSerializer.Serialize(profiles)));
            CurrentProfileStatus.Text = "Đã lưu cấu hình trên máy này.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            CurrentProfileStatus.Text = $"Chưa lưu được cấu hình. {ex.Message}";
        }
    }

    private void LoadProfile_Click(object sender, RoutedEventArgs e)
    {
        if (_editor == null) return;
        try
        {
            if (ReadProfiles().GetValueOrDefault(ProfileKey(_editor)) is not { } profile)
            {
                CurrentProfileStatus.Text = "Chưa lưu cấu hình cho lựa chọn này.";
                return;
            }
            if (_editor.Tool == CamTool.Joints)
            {
                Distribution.SelectedIndex = profile.Spacing == null ? 0 : 1;
                JointAmount.Text = Format(profile.Spacing ?? profile.Count);
                JointWidth.Text = Format(profile.Width);
            }
            else
            {
                DisplayLeads(profile.Entry, profile.Exit);
                AutoStart.IsChecked = profile.FindStart;
            }
            CurrentProfileStatus.Text = "Đã nạp thông số. Kiểm tra trước khi áp dụng.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            CurrentProfileStatus.Text = $"Chưa nạp được cấu hình. {ex.Message}";
        }
    }
}
