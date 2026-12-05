using System;
using System.IO;
using System.Linq;
using System.Media;
using System.Windows.Forms;
using System.Globalization;
using System.ComponentModel;
using System.Runtime.InteropServices;

public partial class Launcher
{
    private string lastShiftAttempt = "";
    private bool shiftAudioBusy;
    private void CheckShiftEndAlert()
    {
        if (exiting || shiftAudioBusy) return;
        DateTime now = DateTime.Now;
        bool card = (now.Hour == 16 && now.Minute == 20) || (now.Hour == 15 && now.Minute == 45);
        bool early = now.Hour == 16 && (now.Minute == 30 || now.Minute == 20);
        bool late = (now.Hour == 0 && now.Minute == 30) || (now.Hour == 15 && now.Minute == 45);
        if (!early && !late) return;
        if (string.IsNullOrEmpty(googleUrl)) return;
        DateTime workDay = now.Hour == 0 ? now.Date.AddDays(-1) : now.Date;
        var shifts = googleEntries.Where(e => e.When.Date == workDay && !e.Continues && !string.IsNullOrEmpty(e.Title));
        bool hasEarly = shifts.Any(e => e.Title.Contains("早番"));
        bool hasLate = shifts.Any(e => e.Title.Contains("遅番"));
        if (hasEarly == hasLate || (early && !hasEarly) || (late && !hasLate)) return;
        string id = (card ? "card-" : "") + workDay.ToString("yyyyMMdd", CultureInfo.InvariantCulture) + (early ? "-early" : "-late");
        if (lastShiftAttempt == id) return;
        lastShiftAttempt = id;
        string marker = Path.Combine(Path.GetDirectoryName(file), "shift-end-" + id + ".done");
        if (File.Exists(marker)) return;
        try
        {
            string audio = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, card ? "shift-card.wav" : "shift-end.wav");
            Directory.CreateDirectory(Path.GetDirectoryName(marker));
            using (var stream = new FileStream(marker, FileMode.CreateNew, FileAccess.Write)) { }
            shiftAudioBusy = true;
            var worker = new BackgroundWorker();
            worker.DoWork += delegate { PlayShiftAt60(audio); };
            worker.RunWorkerCompleted += delegate(object sender, RunWorkerCompletedEventArgs e) {
                shiftAudioBusy = false;
                worker.Dispose();
                if (e.Error != null) {
                    try { File.Delete(marker); } catch { }
                    tray.ShowBalloonTip(5000, Text, "勤務通知: " + e.Error.Message, ToolTipIcon.Warning);
                }
                if (exiting) Close();
            };
            try { worker.RunWorkerAsync(); }
            catch { shiftAudioBusy = false; worker.Dispose(); File.Delete(marker); throw; }
        }
        catch (Exception ex)
        {
            tray.ShowBalloonTip(5000, Text, (card ? "タイムカード通知を再生できません: " : "終業通知を再生できません: ") + ex.Message, ToolTipIcon.Warning);
        }
    }

    private static void PlayShiftAt60(string path)
    {
        using (var player = new SoundPlayer(path)) {
            player.Load();
            object enumerator = null, device = null, endpoint = null;
            try {
                enumerator = new ShiftDeviceEnumerator();
                ShiftDevice dev;
                Marshal.ThrowExceptionForHR(((ShiftEnumerator)enumerator).GetDefaultAudioEndpoint(0, 1, out dev));
                device = dev;
                Guid iid = typeof(ShiftEndpointVolume).GUID;
                Marshal.ThrowExceptionForHR(dev.Activate(ref iid, 23, IntPtr.Zero, out endpoint));
                var volume = (ShiftEndpointVolume)endpoint;
                float oldVolume; bool oldMute;
                Marshal.ThrowExceptionForHR(volume.GetMasterVolumeLevelScalar(out oldVolume));
                Marshal.ThrowExceptionForHR(volume.GetMute(out oldMute));
                Guid context = Guid.Empty;
                try {
                    Marshal.ThrowExceptionForHR(volume.SetMasterVolumeLevelScalar(0.60f, ref context));
                    Marshal.ThrowExceptionForHR(volume.SetMute(false, ref context));
                    player.PlaySync();
                } finally {
                    // Restore both values even if restoring the first fails.
                    try { if (oldMute) Marshal.ThrowExceptionForHR(volume.SetMute(true, ref context)); }
                    finally {
                        try { Marshal.ThrowExceptionForHR(volume.SetMasterVolumeLevelScalar(oldVolume, ref context)); }
                        finally { if (!oldMute) Marshal.ThrowExceptionForHR(volume.SetMute(false, ref context)); }
                    }
                }
            } finally {
                if (endpoint != null) Marshal.ReleaseComObject(endpoint);
                if (device != null) Marshal.ReleaseComObject(device);
                if (enumerator != null) Marshal.ReleaseComObject(enumerator);
            }
        }
    }
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class ShiftDeviceEnumerator { }
    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ShiftEnumerator {
        [PreserveSig] int EnumAudioEndpoints(int flow, int state, out IntPtr devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out ShiftDevice device);
    }
    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ShiftDevice {
        [PreserveSig] int Activate(ref Guid iid, int clsctx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object instance);
    }
    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ShiftEndpointVolume {
        [PreserveSig] int RegisterControlChangeNotify(IntPtr notify);
        [PreserveSig] int UnregisterControlChangeNotify(IntPtr notify);
        [PreserveSig] int GetChannelCount(out uint count);
        [PreserveSig] int SetMasterVolumeLevel(float level, ref Guid context);
        [PreserveSig] int SetMasterVolumeLevelScalar(float level, ref Guid context);
        [PreserveSig] int GetMasterVolumeLevel(out float level);
        [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
        [PreserveSig] int SetChannelVolumeLevel(uint channel, float level, ref Guid context);
        [PreserveSig] int SetChannelVolumeLevelScalar(uint channel, float level, ref Guid context);
        [PreserveSig] int GetChannelVolumeLevel(uint channel, out float level);
        [PreserveSig] int GetChannelVolumeLevelScalar(uint channel, out float level);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid context);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }
}
