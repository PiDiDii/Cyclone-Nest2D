using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Media;
using CycloneNest2D.Core;
using CycloneNest2D.UI;
using Microsoft.Win32;

namespace CycloneNest2D.Desktop;

internal sealed record CamNcexTechnology(string Path, NcexTechnologyProfile Profile, string Key, string? Scope)
{
    internal string Layers => $"Cut {Profile.CutLayer} · Mark {Profile.MarkLayer?.ToString() ?? "—"}";
}

public partial class CamPage
{
    private CamNcexTechnology? _technology;
    private string? _technologyError;

    private void UpdateStatus(CamEditor editor)
    {
        if (_model is not { } model) return;
        var issues = CamReviewDialog.Collect(model, editor, _technology);
        bool ok = issues.Count == 0;
        StatusText.Text = ok ? "Sẵn sàng xuất NCEX" : $"Cần xem lại · {issues.Count} mục";
        StatusPill.SetResourceReference(BackgroundProperty, ok ? "SuccessTintBrush" : "WarningBadgeBgBrush");
        StatusPill.SetResourceReference(ForegroundProperty, ok ? "SuccessTextBrush" : "WarningBadgeTextBrush");
        if (ok) StatusPill.BorderBrush = Brushes.Transparent;
        else StatusPill.SetResourceReference(BorderBrushProperty, "WarningBadgeBorderBrush");
        StatusPill.ToolTip = ok ? "Rà soát mẫu và công nghệ trước khi xuất NCEX"
            : string.Join(Environment.NewLine, issues.Take(3).Select(item => item.Text));
    }

    private static string ProfileScope(NestingPatternItem pattern) =>
        FormattableString.Invariant($"{pattern.Material.Trim().ToUpperInvariant()}|{pattern.Thickness:R}");

    private void UseProfile(string path, NcexTechnologyProfile profile, Stream stream, string? scope)
    {
        string hash = Convert.ToHexString(SHA256.HashData(stream));
        string key = FormattableString.Invariant($"{hash}:{profile.CutLayer}:{profile.MarkLayer?.ToString(CultureInfo.InvariantCulture) ?? "-"}");
        _technology = new(path, profile, key, scope);
        _technologyError = null;
        Technology.TechnologyChanged();
    }

    private void EnsureNcexProfile(NestingPatternItem pattern)
    {
        if (_technology?.Scope == ProfileScope(pattern)) return;
        string path = NcexDefaultTechnology.ReferencePath(AppContext.BaseDirectory);
        try
        {
            // Giữ nguyên tệp trong lúc đọc các lớp và tính mã công nghệ cho dữ liệu học.
            using var stream = File.OpenRead(path);
            UseProfile(path, NcexDefaultTechnology.Load(path), stream, null);
        }
        catch (Exception ex) when (IsNcexError(ex))
        {
            _technology = null;
            _technologyError = $"Không nạp được {Path.GetFileName(path)}. {ex.Message}";
            Technology.TechnologyChanged();
        }
    }

    internal static bool IsNcexError(Exception ex) => ex is IOException or UnauthorizedAccessException or InvalidDataException
        or System.Xml.XmlException or ArgumentException or NotSupportedException or InvalidOperationException or Win32Exception;

    private CamNcexTechnology? LoadNcexProfile(Window owner, NestingPatternItem pattern, CamEditor editor)
    {
        var file = new OpenFileDialog
        {
            Title = "Chọn NCEX tham chiếu có công nghệ đã xác nhận",
            Filter = "Bodor Thinker (*.ncex)|*.ncex",
            CheckFileExists = true
        };
        try
        {
            if (file.ShowDialog(owner) != true) return null;
            using var stream = File.OpenRead(file.FileName);
            var template = NcexTechnologyTemplate.Load(file.FileName);
            string context = $"{pattern.Material} · {pattern.Thickness:0.###} mm\n{Path.GetFileName(file.FileName)}";
            var dialog = new NcexProfileDialog(owner, template, context, editor.Paths.Any(p => p.Kind == CamPathKind.Mark));
            if (dialog.ShowDialog() != true || dialog.Profile == null) return null;
            UseProfile(file.FileName, dialog.Profile, stream, ProfileScope(pattern));
            return _technology;
        }
        catch (Exception ex) when (IsNcexError(ex))
        {
            ConfirmationDialog.Error(owner, "Không thể nạp công nghệ NCEX", ex.Message);
            return null;
        }
    }

    private void Review_Click(object sender, RoutedEventArgs e) => ReviewPattern(false);
    private void ExportNcex_Click(object sender, RoutedEventArgs e) => ReviewPattern(true);
    private void ReviewFoot_Click(object sender, RoutedEventArgs e) => ReviewPattern(false);

    private static string? PickNcexDestination(Window owner, string fileName, string? directory)
    {
        var picker = new SaveFileDialog
        {
            Title = "Xuất mẫu gia công cho Bodor Thinker 3.0",
            Filter = "Bodor Thinker (*.ncex)|*.ncex",
            DefaultExt = ".ncex",
            AddExtension = true,
            FileName = fileName,
            InitialDirectory = directory ?? "",
            // Xác nhận ghi đè cùng với đường dẫn đầy đủ và công nghệ trước khi ghi.
            OverwritePrompt = false
        };
        return picker.ShowDialog(owner) == true ? picker.FileName : null;
    }

    private void ReviewPattern(bool focusDestination)
    {
        if (_model is not { IsIdle: true, SelectedNestingPattern: { } pattern } model ||
            Drawing.Editor is not { } editor || Window.GetWindow(this) is not { } owner) return;
        editor.PickingStart = false;
        Technology.Stop();
        Technology.CancelRunningOrder();
        EnsureNcexProfile(pattern);
        var dialog = new CamReviewDialog(owner, model, pattern, editor, _technology, _technologyError,
            win => LoadNcexProfile(win, pattern, editor), PickNcexDestination, focusDestination, Technology.OrderSelector.HasChanges);
        dialog.ShowDialog();
        if (!ReferenceEquals(Drawing.Editor, editor)) return;
        UpdateStatus(editor);
        if (dialog.RequestedStage is { } stage) GoToStage(stage);
    }
}
