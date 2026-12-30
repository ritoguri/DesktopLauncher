using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Microsoft.Win32;

public class Repair {
    const string Title="WidgeTribe 開発版の復旧";
    static string backup;
    static bool Valid(string root) {
        return !String.IsNullOrEmpty(root) && Path.IsPathRooted(root) &&
            new[]{"Update.cs","Launcher.cs","Update.ps1","Start.cmd"}.All(f=>File.Exists(Path.Combine(root,f))) &&
            File.ReadAllText(Path.Combine(root,"Launcher.cs")).Contains("RinaDesktopLauncher");
    }
    static string Locate() {
        string desk=Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        string root=Path.Combine(desk,"DesktopLauncher");
        using(var k=Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run")){
            string start=k==null?null:k.GetValue("DesktopLauncher") as string;
            if(!String.IsNullOrEmpty(start)){
                string path=Path.GetDirectoryName(start.Trim('"'));
                if(Valid(path))root=path;
            }
        }
        if(Valid(root)){
            var answer=MessageBox.Show("この開発版を更新しますか？\n"+root+"\n\n設定と音声ファイルは残ります。「いいえ」で別の場所を選べます。",Title,MessageBoxButtons.YesNoCancel);
            if(answer==DialogResult.Yes)return root;
            if(answer==DialogResult.Cancel)return null;
        }
        using(var pick=new OpenFileDialog{Title="今の DesktopLauncher フォルダーの WidgeTribe.exe を選択",Filter="WidgeTribe|WidgeTribe.exe;Start.cmd",InitialDirectory=desk}){
            if(pick.ShowDialog()!=DialogResult.OK)return null;
            return Path.GetDirectoryName(pick.FileName);
        }
    }
    public static void Install(string root){
        if(!Valid(root))throw new Exception("開発版のフォルダーを確認してください。");
        var match=Regex.Match(File.ReadAllText(Path.Combine(root,"Update.cs")),@"CurrentVersion\s*=\s*(\d+)");
        if(!match.Success||Int32.Parse(match.Groups[1].Value)>VERSION_NUMBER)throw new Exception("対象外のバージョンです。");
        var asm=Assembly.GetExecutingAssembly();
        var files=asm.GetManifestResourceNames();
        if(!files.Contains("WidgeTribe.exe")||!files.Contains("Update.ps1"))throw new Exception("復旧用ファイルが不足しています。");
        backup=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"RITONA","RepairBackup",Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(backup);
        foreach(var name in files){
            string dest=Path.Combine(root,name);
            if(File.Exists(dest))File.Copy(dest,Path.Combine(backup,name));
            using(var src=asm.GetManifestResourceStream(name))
            using(var stream=File.Create(Path.Combine(backup,name+".new")))src.CopyTo(stream);
        }
        var changed=new System.Collections.Generic.List<string>();
        try{
            foreach(var name in files.OrderBy(n=>n=="WidgeTribe.exe"?0:1)){
                File.Copy(Path.Combine(backup,name+".new"),Path.Combine(root,name),true);
                changed.Add(name);
            }
        }catch{
            foreach(string name in changed){
                string old=Path.Combine(backup,name);
                if(File.Exists(old))File.Copy(old,Path.Combine(root,name),true);
            }
            throw;
        }
    }
    [STAThread] static void Main(){
        try{
            Application.EnableVisualStyles();
            string root=Locate(); if(root==null)return;
            string exe=Path.Combine(root,"WidgeTribe.exe");
            bool first;
            using(var mutex=new System.Threading.Mutex(true,@"Local\RinaDesktopLauncher",out first)){
                if(!first)throw new Exception("起動中の開発版を通知領域から終了し、もう一度実行してください。");
                Install(root);
                using(var k=Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run",true)){
                    string old=k==null?null:k.GetValue("DesktopLauncher") as string;
                    if(!String.IsNullOrEmpty(old)&&String.Equals(Path.GetDirectoryName(old.Trim('"')),root,StringComparison.OrdinalIgnoreCase))
                        k.SetValue("DesktopLauncher","\""+exe+"\"");
                }
                mutex.ReleaseMutex();
            }
            var p=Process.Start(new ProcessStartInfo(exe){WorkingDirectory=root});
            if(p.WaitForExit(4500))throw new Exception("起動直後に終了しました。終了コード "+p.ExitCode);
        }catch(Exception e){MessageBox.Show(e.Message+(backup==null?"":"\nバックアップ先\n"+backup),Title,MessageBoxButtons.OK,MessageBoxIcon.Warning);}
    }
}