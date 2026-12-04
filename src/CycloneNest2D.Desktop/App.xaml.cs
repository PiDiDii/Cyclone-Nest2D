using System.IO;
using System.Globalization;
using System.Text.Json;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Threading;
using CycloneNest2D.UI;

namespace CycloneNest2D.Desktop;

public partial class App : Application
{
    private bool _dispatcherExceptionReported;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        try
        {
            // Mặc định WPF dùng en-US để hiển thị/nhập số. Dùng định dạng số của Windows (dấu phẩy thập phân kiểu Việt Nam...).
            FrameworkElement.LanguageProperty.OverrideMetadata(
                typeof(FrameworkElement),
                new FrameworkPropertyMetadata(XmlLanguage.GetLanguage(CultureInfo.CurrentCulture.IetfLanguageTag)));

            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var settings = new NestSettings();
            try
            {
                settings.LoadFrom(NestSettings.DefaultFilePath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
            {
                ConfirmationDialog.Warn(null, "Không thể đọc thiết lập",
                    $"Không thể nạp thiết lập đã lưu. Ứng dụng sẽ dùng thiết lập mặc định.\n\n{ex.Message}");
                settings.ResetDefaults();
            }

            ProjectHistory history;
            try
            {
                history = ProjectHistory.Load(ProjectHistory.DefaultFilePath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
            {
                ConfirmationDialog.Warn(null, "Lịch sử dự án", $"Không thể đọc lịch sử dự án.\n\n{ex.Message}");
                history = new ProjectHistory(ProjectHistory.DefaultFilePath);
            }

            var window = new MainWindow(settings, history) { WindowState = WindowState.Maximized };
            MainWindow = window;
            ShutdownMode = ShutdownMode.OnMainWindowClose;
            window.Show();
            window.Activate();

            if (!window.OpenStartupProject(e.Args)) Shutdown();
        }
        catch (Exception ex)
        {
            string logPath = LogException(ex);
            ShowFatalError("Lỗi khởi động Cyclone Nest2D",
                $"Cyclone Nest2D không thể khởi động.\n\n{ex.Message}\n\nChi tiết lỗi: {logPath}");
            Shutdown(1);
        }
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        e.Handled = true;
        if (_dispatcherExceptionReported) return;
        _dispatcherExceptionReported = true;

        string logPath = LogException(e.Exception);
        ShowFatalError("Lỗi Cyclone Nest2D",
            $"Đã xảy ra lỗi khi chạy Cyclone Nest2D.\n\n{e.Exception.Message}\n\nChi tiết lỗi: {logPath}");
        Shutdown(1);
    }

    private void ShowFatalError(string title, string message)
    {
        try { ConfirmationDialog.Error(MainWindow, title, message); }
        catch (Exception ex)
        {
            LogException(ex);
            // The native alert can still report the original error if WPF resources fail to load.
            MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private static string LogException(Exception ex)
    {
        try
        {
            string directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Nesting2D");
            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, "startup-error.log");
            File.AppendAllText(path, $"[{DateTime.Now:O}] {ex}\n{new string('-', 80)}\n");
            return path;
        }
        catch
        {
            return "không thể ghi file log trong AppData\\Roaming\\Nesting2D";
        }
    }
}
