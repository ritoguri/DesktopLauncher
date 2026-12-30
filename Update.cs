using System;
using System.IO;
using System.Net;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using System.Diagnostics;
using System.ComponentModel;

public partial class Launcher {
    private bool updateBusy;
    private int lastNotifiedUpdate;
    private DateTime nextUpdateCheckUtc = DateTime.UtcNow.AddHours(1);
    private sealed class ReleaseNotice { public int Version; public string Url; public string Notes; }
    private const int CurrentVersion=43;
    private Form historyWindow;
    private string SeenVersionPath {
        get { return Path.Combine(Path.GetDirectoryName(file),"last-seen-version.txt"); }
    }

    private void SetupUpdateHistory(ContextMenuStrip trayMenu) {
        foreach(var menu in new[]{trayMenu,navigationMenu})
            menu.Items.Add("更新履歴（v"+CurrentVersion+"）",null,delegate { OpenHistory(false); });
    }

    private void ShowNewChanges() {
        try {
            int seen;
            if(File.Exists(SeenVersionPath) &&
               int.TryParse(File.ReadAllText(SeenVersionPath),out seen) && seen>=CurrentVersion) return;
        } catch(IOException) {} catch(UnauthorizedAccessException) {}
        OpenHistory(true);
    }

    private void OpenHistory(bool automatic) {
        if(historyWindow!=null && !historyWindow.IsDisposed) {
            historyWindow.WindowState=FormWindowState.Normal;
            historyWindow.Activate();
            return;
        }
        string changes;
        try {
            changes=File.ReadAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"CHANGELOG.txt"),System.Text.Encoding.UTF8);
        } catch(IOException) { changes=null; } catch(UnauthorizedAccessException) { changes=null; }
        if(string.IsNullOrWhiteSpace(changes)) {
            if(!automatic) Process.Start("https://github.com/ritoguri/DesktopLauncher/releases");
            return;
        }
        var d=new Form { Icon=this.Icon, Text="WidgeTribe の更新履歴",Width=560,Height=440,
            MinimumSize=new System.Drawing.Size(350,250),StartPosition=FormStartPosition.Manual,TopMost=TopMost };
        d.Bounds=FitDesktop(Screen.FromControl(this).WorkingArea,d.Size,null);
        var header=new Label { Dock=DockStyle.Top,Height=54,TextAlign=System.Drawing.ContentAlignment.MiddleLeft,
            Text=automatic?"    v"+CurrentVersion+" の新機能・変更点":"    更新履歴    ｜    現在のバージョン  v"+CurrentVersion };
        var notes=new TextBox { Dock=DockStyle.Fill,Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Vertical,
            Font=new System.Drawing.Font("Yu Gothic UI",11),BackColor=System.Drawing.SystemColors.Window,
            Text=changes.Replace("\r\n","\n").Replace("\n",Environment.NewLine) };
        var footer=new FlowLayoutPanel { Dock=DockStyle.Bottom,Height=46,FlowDirection=FlowDirection.RightToLeft };
        var close=new Button { Text="閉じる",Width=96,Height=32 };
        close.Click+=delegate { d.Close(); };
        footer.Controls.Add(close);
        d.Controls.Add(notes);d.Controls.Add(header);d.Controls.Add(footer);
        d.CancelButton=close;
        d.ActiveControl=close;
        d.FormClosed+=delegate { historyWindow=null; notes.Font.Dispose(); };
        d.Shown+=delegate {
            if(!automatic) return;
            try {
                Directory.CreateDirectory(Path.GetDirectoryName(SeenVersionPath));
                File.WriteAllText(SeenVersionPath,CurrentVersion.ToString());
            } catch(IOException) {} catch(UnauthorizedAccessException) {}
        };
        historyWindow=d;
        d.Show(this);
    }

    private static string NoticeSummary(string notes) {
        if(string.IsNullOrWhiteSpace(notes)) return "更新後に「更新履歴」で変更点を確認できます。";
        var match=Regex.Match(notes,@"(?m)^・([^\r\n]+)");
        string line=match.Success?match.Groups[1].Value:notes.Trim().Split('\r','\n')[0];
        if(line.Contains("https://")) return "更新後に「更新履歴」で変更点を確認できます。";
        return line.Length>120?line.Substring(0,119)+"…":line;
    }

    private void CheckUpdate(bool manual) {
        if(updateBusy || exiting || installingUpdate)return;
        updateBusy=true;
        var worker=new BackgroundWorker();
        worker.DoWork+=delegate(object sender,DoWorkEventArgs e){
            ServicePointManager.SecurityProtocol=(SecurityProtocolType)3072;
            using(var client=new WebClient()){
                client.Encoding=System.Text.Encoding.UTF8;
                client.Headers[HttpRequestHeader.UserAgent]="DesktopLauncher-v"+CurrentVersion;
                string json=client.DownloadString("https://api.github.com/repos/ritoguri/DesktopLauncher/releases/latest");
                var tag=Regex.Match(json,"\"tag_name\"\\s*:\\s*\"v?(\\d+)\"");
                int version; if(!tag.Success||!int.TryParse(tag.Groups[1].Value,out version))throw new Exception("リリースのタグは v22 のような形式にしてください。");
                if(version<=CurrentVersion)return;
                string url="https://github.com/ritoguri/DesktopLauncher/releases/download/v"+version+"/DesktopLauncher-v"+version+".zip";
                if(!json.Contains(url))throw new Exception("更新用ZIPが公開されていません。");
                string notes = "";
                var serializer = new System.Web.Script.Serialization.JavaScriptSerializer();
                serializer.MaxJsonLength = int.MaxValue;
                var release = serializer.DeserializeObject(json) as System.Collections.Generic.Dictionary<string, object>;
                object body;
                if(release != null && release.TryGetValue("body",out body) && body != null) notes = body.ToString();
                e.Result=new ReleaseNotice { Version=version, Url=url, Notes=notes };
            }
        };
        worker.RunWorkerCompleted+=delegate(object sender,RunWorkerCompletedEventArgs e){
            updateBusy=false;
            if(e.Error!=null){if(manual)MessageBox.Show(e.Error.Message,"更新確認");return;}
            var release=e.Result as ReleaseNotice;
            if(release==null){if(manual)MessageBox.Show("最新版です (v"+CurrentVersion+")");return;}
            if(!manual && File.Exists(UpdatePauseFile))return;
            if(!manual && lastNotifiedUpdate==release.Version)return;
            lastNotifiedUpdate=release.Version;
            string url=release.Url;
            tray.ShowBalloonTip(8000,"WidgeTribe 更新のお知らせ","v"+CurrentVersion+" → v"+release.Version+" が利用できます。"+Environment.NewLine+NoticeSummary(release.Notes),ToolTipIcon.Info);
            if(exiting || installingUpdate)return;
            if((manual || !preferences.AutoUpdate) && !ShowReleaseNotice(release))return;
            try {
                string script=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Update.ps1");
                if(!File.Exists(script))throw new Exception("Update.ps1 がありません。");
                StartSafeUpdate(script,url);
            }catch(Exception ex){MessageBox.Show(ex.Message);}
        };
        worker.RunWorkerAsync();
    }

    private bool ShowReleaseNotice(ReleaseNotice release) {
        using(var d=new Form { Icon=this.Icon, Text="WidgeTribe 更新のお知らせ", Width=590, Height=460, StartPosition=FormStartPosition.CenterScreen, TopMost=TopMost, Font=Font }) {
            var header=new Label { Dock=DockStyle.Top, Height=55, Text="  現在 v"+CurrentVersion+"   →   新バージョン v"+release.Version, TextAlign=System.Drawing.ContentAlignment.MiddleLeft };
            var notes=new TextBox { Dock=DockStyle.Fill, Multiline=true, ReadOnly=true, ScrollBars=ScrollBars.Vertical, Text=string.IsNullOrWhiteSpace(release.Notes)?"更新内容はリリースページで確認できます。":release.Notes.Replace("\r\n","\n").Replace("\n",Environment.NewLine) };
            var bar=new FlowLayoutPanel { Dock=DockStyle.Bottom, Height=45, FlowDirection=FlowDirection.RightToLeft };
            var later=new Button { Text="あとで", AutoSize=true, DialogResult=DialogResult.Cancel };
            var install=new Button { Text="今すぐ更新", AutoSize=true, DialogResult=DialogResult.OK };
            bar.Controls.Add(later);bar.Controls.Add(install);
            d.Controls.Add(notes);d.Controls.Add(header);d.Controls.Add(bar);
            d.CancelButton=later;
            return d.ShowDialog(this)==DialogResult.OK;
        }
    }
    private bool installingUpdate;
    private string UpdatePauseFile {get{return Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"update-paused.flag");}}
    private void StartSafeUpdate(string script,string url){
        string signal="Local\\WidgeTribeUpdate"+Guid.NewGuid().ToString("N");
        var ready=new System.Threading.EventWaitHandle(false,System.Threading.EventResetMode.ManualReset,signal);
        var watch=new System.Windows.Forms.Timer{Interval=250};
        Process child;
        try {
            string shell=Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0\powershell.exe");
            child=Process.Start(new ProcessStartInfo(shell,"-NoProfile -ExecutionPolicy Bypass -File \""+script+"\" -Url \""+url+"\" -LauncherPid "+Process.GetCurrentProcess().Id+" -Signal "+signal){UseShellExecute=false,CreateNoWindow=true});
        } catch {ready.Dispose();watch.Dispose();throw;}
        installingUpdate=true;
        watch.Tick+=delegate{
            bool finished=child.HasExited;
            if(!finished && (!ready.WaitOne(0) || shiftAudioBusy || Array.Exists(OwnedForms,f=>f.Modal)))return;
            watch.Stop(); watch.Dispose(); ready.Dispose(); child.Dispose();
            installingUpdate=false;
            if(!finished){exiting=true;Close();}
        };
        watch.Start();
    }
    private void PollUpdateNotice() {
        if(DateTime.UtcNow<nextUpdateCheckUtc)return;
        nextUpdateCheckUtc=DateTime.UtcNow.AddHours(1);
        CheckUpdate(false);
    }
}
