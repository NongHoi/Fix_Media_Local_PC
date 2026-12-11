using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AudioBoostOne.Core;

namespace AudioBoostOne;

public partial class MainWindow : Window
{
    private DeepSystemReport _report = new();

    public MainWindow()
    {
        InitializeComponent();
        RunDeepScan();
    }

    private void NavItem_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || sender is not RadioButton rb) return;
        string tag = rb.Tag?.ToString() ?? "0";
        PageOverview.Visibility = tag == "0" ? Visibility.Visible : Visibility.Collapsed;
        PageUsb.Visibility = tag == "1" ? Visibility.Visible : Visibility.Collapsed;
        PageJack.Visibility = tag == "2" ? Visibility.Visible : Visibility.Collapsed;
        PageTopology.Visibility = tag == "3" ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RunDeepScan()
    {
        _report = DeepForensicsService.ScanDeep();

        FindingsList.ItemsSource = _report.Findings;
        UsbOffloadGrid.ItemsSource = _report.UsbSst.OffloadEntries;
        EndpointsGrid.ItemsSource = _report.Endpoints;
        DtsParamsGrid.ItemsSource = _report.DtsAttenuationParams;
        TopologyGrid.ItemsSource = _report.TopologyNodes;
        SessionsGrid.ItemsSource = _report.Sessions;
        BackupsGrid.ItemsSource = RootFixEngine.ListBackups();

        bool hasDts = _report.DtsAttenuationParams.Count > 0;
        DtsParamsGrid.Visibility = hasDts ? Visibility.Visible : Visibility.Collapsed;
        DtsEmptyText.Visibility = hasDts ? Visibility.Collapsed : Visibility.Visible;

        int criticals = _report.Findings.Count(f => f.Severity is "CRITICAL" or "HIGH");
        FindingsBadgeText.Text = criticals > 0
            ? $"Có {criticals} vấn đề cần xử lý"
            : "Âm thanh khỏe mạnh";
        FindingsDot.Fill = (Brush)FindResource(criticals > 0 ? "AccentRed" : "AccentGreen");

        var defEp = _report.Endpoints.FirstOrDefault(e => e.IsDefaultConsole);
        HeaderSummaryText.Text = defEp != null
            ? $"Đang phát mặc định: {defEp.FriendlyName} ({defEp.ConnectionType})  •  Driver Realtek: {_report.CodecAudit.ActiveInf} v{_report.CodecAudit.ActiveVersion}"
            : "Không phát hiện thiết bị phát mặc định.";

        string duckStr = _report.UserDuckingPreference switch
        {
            0 => "Mute(0)",
            1 => "Giảm 80%",
            2 => "Giảm 50%",
            3 => "Đã tắt",
            _ => "N/A"
        };
        ServicesText.Text =
            $"Audiosrv: {_report.AudiosrvStatus}\n" +
            $"Intel SST: {_report.IntelAudioServiceStatus}  |  Realtek: {_report.RealtekServiceStatus}\n" +
            $"Ducking: {duckStr}";

        UpdateDeviceCards();

        // USB SST Summary
        var usb = _report.UsbSst;
        if (!string.IsNullOrEmpty(usb.ClassSubkeyPath))
        {
            string blk = usb.BlockListedDevices.Count > 0 ? string.Join(", ", usb.BlockListedDevices) : "(trống)";
            string act = usb.ActiveUsbAudioVidPids.Count > 0 ? string.Join(", ", usb.ActiveUsbAudioVidPids) : "(không có)";
            UsbSstSummaryText.Text =
                $"Driver: {usb.InfName} v{usb.DriverVersion}  •  Intel SST USB PnP: {(usb.IsPnpEnabled ? "ĐANG BẬT" : "ĐÃ TẮT (dùng driver Windows gốc)")}\n" +
                $"USB Audio đang cắm: {act}  •  UAOLBlockList: {blk}";
        }
        else
        {
            UsbSstSummaryText.Text = "Không tìm thấy driver Intel SST for USB Audio.";
        }

        // Codec Driver Summary
        var ca = _report.CodecAudit;
        string candText = ca.BetterOemCandidates.Count > 0
            ? string.Join(" | ", ca.BetterOemCandidates.Select(c => $"{c.InfFileName} v{c.DriverVersion} ({c.DriverDate})"))
            : "Không tìm thấy gói OEM nào khác.";
        CodecDriverSummaryText.Text =
            $"Hardware ID: {ca.PrimaryHardwareId}\n" +
            $"Driver đang cài: {ca.ActiveDesc} — {ca.ActiveInf} v{ca.ActiveVersion} ({ca.ActiveDate}) {(ca.IsMismatchedOldGeneric ? "[⚠ Bản generic cũ]" : "[✓ Chuẩn OEM]")}\n" +
            $"DriverStore khớp HardwareID: {candText}";

        InstallBestOemDriverBtn.IsEnabled = ca.BetterOemCandidates.Count > 0;
    }

    private void UpdateDeviceCards()
    {
        var usbEp = _report.Endpoints.FirstOrDefault(e => !e.IsVirtual && e.ConnectionType == "USB");
        if (usbEp != null)
        {
            UsbCardNameText.Text = usbEp.FriendlyName;
            UsbCardVolText.Text = usbEp.IsMuted ? "MUTE" : $"{usbEp.MasterScalar:P0}";
            bool usbWarn = usbEp.SpatialSoundEnabled || _report.UsbSst.IsPnpEnabled || (usbEp.DisableSysFx != true && usbEp.ApoSlots.Count > 0);
            UsbCardDot.Fill = (Brush)FindResource(usbWarn ? "AccentAmber" : "AccentGreen");

            string driverMode = _report.UsbSst.IsPnpEnabled ? "Intel SST USB" : "Windows USB gốc";
            string sysFxText = usbEp.DisableSysFx == true ? "SysFx: Tắt (Sạch)" : $"APO: {usbEp.ApoSummary}";
            UsbCardDetailText.Text = $"{usbEp.MixFormatText}  •  {driverMode}\nSpatial: {usbEp.SpatialName}  •  {sysFxText}";
        }
        else
        {
            UsbCardNameText.Text = "Chưa cắm tai nghe USB";
            UsbCardVolText.Text = "—";
            UsbCardDot.Fill = (Brush)FindResource("TextMuted");
            UsbCardDetailText.Text = "Cắm tai nghe USB rồi bấm Quét lại hệ thống.";
        }

        var jackEp = _report.Endpoints.FirstOrDefault(e => !e.IsVirtual && e.ConnectionType.Contains("3.5mm"));
        if (jackEp != null)
        {
            JackCardNameText.Text = jackEp.FriendlyName;
            JackCardVolText.Text = jackEp.IsMuted ? "MUTE" : $"{jackEp.MasterScalar:P0}";
            bool jackWarn = _report.CodecAudit.IsMismatchedOldGeneric || jackEp.SpatialSoundEnabled || (jackEp.DisableSysFx != true && jackEp.ApoSlots.Count > 0);
            JackCardDot.Fill = (Brush)FindResource(jackWarn ? "AccentAmber" : "AccentGreen");

            string drvTag = _report.CodecAudit.IsMismatchedOldGeneric ? "Driver cũ 2017" : $"OEM {_report.CodecAudit.ActiveVersion}";
            string sysFxText = jackEp.DisableSysFx == true ? "SysFx: Tắt (Sạch)" : $"APO: {jackEp.ApoSlots.Count} bộ lọc đang chạy";
            JackCardDetailText.Text = $"{jackEp.MixFormatText}  •  {drvTag}\nSpatial: {jackEp.SpatialName}  •  {sysFxText}";
        }
        else
        {
            JackCardNameText.Text = "Không thấy ngõ Realtek 3.5mm";
            JackCardVolText.Text = "—";
            JackCardDot.Fill = (Brush)FindResource("TextMuted");
            JackCardDetailText.Text = "Kiểm tra lại dịch vụ âm thanh Windows.";
        }
    }

    private void SetLog(string text)
    {
        FooterLogText.Text = $"[{DateTime.Now:HH:mm:ss}] {text}";
    }

    // --- Actions ---

    private void RescanBtn_Click(object sender, RoutedEventArgs e)
    {
        RunDeepScan();
        SetLog("Đã hoàn tất quét sâu Driver, USB Offload, Spatial Sound, APO, Topology và Sessions.");
    }

    private void TestSoundBtn_Click(object sender, RoutedEventArgs e)
    {
        TestToneGenerator.PlayTestChime(0.18f);
        SetLog("Đang phát âm thanh thử nghiệm...");
    }

    private void CleanAudioBtn_Click(object sender, RoutedEventArgs e)
    {
        var confirm = MessageBox.Show(
            "Thao tác này sẽ:\n" +
            "1. Tắt Windows Sonic / Spatial Sound đang làm méo/dội tiếng trên tai nghe.\n" +
            "2. Đặt Disable_SysFx = 1 (tắt Microsoft Home Theater APO & DTS Room/TruBass/Limiter gây vỡ tiếng) trên cả USB và Jack 3.5mm.\n" +
            "3. Backup Registry tự động và khởi động lại Windows Audio.\n\nTiếp tục?",
            "Làm sạch âm thanh bị vỡ",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (confirm != MessageBoxResult.Yes) return;

        var (ok, msg) = RootFixEngine.CleanAudioQualityElevated(_report);
        RunDeepScan();
        SetLog(msg);
        MessageBox.Show(msg, "Làm sạch âm thanh", MessageBoxButton.OK, ok ? MessageBoxImage.Information : MessageBoxImage.Warning);
    }

    private void FixMixerOnlyBtn_Click(object sender, RoutedEventArgs e)
    {
        string msg = RootFixEngine.FixMixerTopologyAndDucking();
        RunDeepScan();
        SetLog(msg);
    }

    private void FixAllBtn_Click(object sender, RoutedEventArgs e)
    {
        var confirm = MessageBox.Show(
            "AudioFix One sẽ tạo backup Registry (.reg) tự động, sau đó thực hiện các bước sửa lỗi gốc bạn đã chọn (có thể hiện hộp thoại UAC và khởi động lại Windows Audio).\n\nTiếp tục?",
            "Xác nhận Fix Tận Gốc",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (confirm != MessageBoxResult.Yes) return;

        var (ok, msg) = RootFixEngine.FixAllRootCauses(
            _report,
            disableIntcSstUsb: OptDisableIntcUsbChk.IsChecked == true,
            disableOemSysFxOnAll: OptDisableSysFxChk.IsChecked == true,
            cleanEqApoHooks: OptCleanEqApoChk.IsChecked == true,
            updateRealtekOemDriver: OptUpdateRealtekOemChk.IsChecked == true);

        RunDeepScan();
        SetLog(msg);
        MessageBox.Show(msg, ok ? "Hoàn tất Fix Tận Gốc" : "Cảnh báo", MessageBoxButton.OK, ok ? MessageBoxImage.Information : MessageBoxImage.Warning);
    }

    private void FixUsbOffloadBtn_Click(object sender, RoutedEventArgs e)
    {
        var (ok, msg) = RootFixEngine.FixIntelSstUsbOffloadElevated(_report.UsbSst, alsoDisableIntcUsb: false);
        RunDeepScan();
        SetLog(msg);
        MessageBox.Show(msg, "Fix USB Offload", MessageBoxButton.OK, ok ? MessageBoxImage.Information : MessageBoxImage.Warning);
    }

    private void DisableIntcUsbBtn_Click(object sender, RoutedEventArgs e)
    {
        var (ok, msg) = RootFixEngine.SetIntelSstUsbEnabledElevated(_report.UsbSst.PnpInstanceId, enable: false);
        RunDeepScan();
        SetLog(msg);
        MessageBox.Show(msg, "Tắt Intel SST USB Audio", MessageBoxButton.OK, ok ? MessageBoxImage.Information : MessageBoxImage.Warning);
    }

    private void EnableIntcUsbBtn_Click(object sender, RoutedEventArgs e)
    {
        var (ok, msg) = RootFixEngine.SetIntelSstUsbEnabledElevated(_report.UsbSst.PnpInstanceId, enable: true);
        RunDeepScan();
        SetLog(msg);
    }

    private void InstallBestOemDriverBtn_Click(object sender, RoutedEventArgs e)
    {
        var best = _report.CodecAudit.BetterOemCandidates.FirstOrDefault();
        if (best == null) return;

        var confirm = MessageBox.Show(
            $"Sẽ cập nhật driver Realtek từ {_report.CodecAudit.ActiveInf} ({_report.CodecAudit.ActiveVersion}) sang {best.InfFileName} ({best.DriverVersion}, {best.DriverDate}) khớp chính xác HardwareID của máy.\n\nTiếp tục?",
            "Cài đặt Driver Realtek OEM",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (confirm != MessageBoxResult.Yes) return;

        var (ok, msg) = RootFixEngine.InstallCodecOemDriverElevated(_report.CodecAudit, best);
        RunDeepScan();
        SetLog(msg);
        MessageBox.Show(msg, "Cập nhật Driver Realtek", MessageBoxButton.OK, ok ? MessageBoxImage.Information : MessageBoxImage.Warning);
    }

    private void CleanEqApoBtn_Click(object sender, RoutedEventArgs e)
    {
        var physicals = _report.Endpoints.Where(ep => !ep.IsVirtual).ToList();
        var (ok, msg) = RootFixEngine.CleanEqualizerApoHooksElevated(physicals);
        RunDeepScan();
        SetLog(msg);
    }

    private EndpointDeepInfo? GetSelectedEndpoint()
    {
        var ep = EndpointsGrid.SelectedItem as EndpointDeepInfo
                 ?? _report.Endpoints.FirstOrDefault(x => !x.IsVirtual);
        if (ep == null) MessageBox.Show("Hãy chọn 1 thiết bị trong bảng bên dưới trước.", "AudioFix One");
        return ep;
    }

    private void DisableSysFxBtn_Click(object sender, RoutedEventArgs e)
    {
        var ep = GetSelectedEndpoint();
        if (ep == null) return;
        var (ok, msg) = RootFixEngine.SetEndpointSysFxDisabledElevated(ep, disableSysFx: true);
        RunDeepScan();
        SetLog(msg);
    }

    private void EnableSysFxBtn_Click(object sender, RoutedEventArgs e)
    {
        var ep = GetSelectedEndpoint();
        if (ep == null) return;
        var (ok, msg) = RootFixEngine.SetEndpointSysFxDisabledElevated(ep, disableSysFx: false);
        RunDeepScan();
        SetLog(msg);
    }

    private void RestoreSelectedBackupBtn_Click(object sender, RoutedEventArgs e)
    {
        if (BackupsGrid.SelectedItem is not BackupFileInfo bf)
        {
            MessageBox.Show("Hãy chọn 1 file backup trong bảng để khôi phục.", "AudioFix One");
            return;
        }
        var (ok, msg) = RootFixEngine.RestoreBackupElevated(bf.FullPath);
        RunDeepScan();
        SetLog(msg);
        MessageBox.Show(msg, "Khôi phục Backup", MessageBoxButton.OK, ok ? MessageBoxImage.Information : MessageBoxImage.Warning);
    }
}
