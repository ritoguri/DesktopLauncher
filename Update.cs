using System;
using System.IO;
using System.Net;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using System.Diagnostics;
using System.ComponentModel;

public partial class Launcher {
    private bool updateBusy;
    private const int CurrentVersion=26;
    private void CheckUpdate(bool manual) {
        if(updateBusy)return;
        updateBusy=true;
        var worker=new BackgroundWorker();
        worker.DoWork+=delegate(object sender,DoWorkEventArgs e){
            ServicePointManager.SecurityProtocol=(SecurityProtocolType)3072;
            using(var client=new WebClient()){
                client.Headers[HttpRequestHeader.UserAgent]="DesktopLauncher-v"+CurrentVersion;
                string json=client.DownloadString("https://api.github.com/repos/ritoguri/DesktopLauncher/releases/latest");
                var tag=Regex.Match(json,"\"tag_name\"\\s*:\\s*\"v?(\\d+)\"");
                int version; if(!tag.Success||!int.TryParse(tag.Groups[1].Value,out version))throw new Exception("リリースのタグは v22 のような形式にしてください。");
                if(version<=CurrentVersion)return;
                string url="https://github.com/ritoguri/DesktopLauncher/releases/download/v"+version+"/DesktopLauncher-v"+version+".zip";
                if(!json.Contains(url))throw new Exception("更新用ZIPが公開されていません。");
                e.Result=url;
            }
        };
        worker.RunWorkerCompleted+=delegate(object sender,RunWorkerCompletedEventArgs e){
            updateBusy=false;
            if(e.Error!=null){if(manual)MessageBox.Show(e.Error.Message,"更新確認");return;}
            string url=e.Result as string;
            if(url==null){if(manual)MessageBox.Show("最新版です (v"+CurrentVersion+")");return;}
            if(!preferences.AutoUpdate && MessageBox.Show("最新版を取得して再起動しますか？","更新",MessageBoxButtons.YesNo)!=DialogResult.Yes)return;
            try {
                string script=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Update.ps1");
                if(!File.Exists(script))throw new Exception("Update.ps1 がありません。");
                Process.Start(new ProcessStartInfo("powershell.exe","-NoProfile -ExecutionPolicy Bypass -File \""+script+"\" -Url \""+url+"\" -LauncherPid "+Process.GetCurrentProcess().Id){UseShellExecute=false});
            }catch(Exception ex){MessageBox.Show(ex.Message);}
        };
        worker.RunWorkerAsync();
    }
}
