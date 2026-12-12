using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

public class DesktopOptions {
    public bool ShowUsage = true;
    public string Monitor;
    public Point Offset;
    public List<PartStyle> Styles = new List<PartStyle>();
}
public class PartStyle {
    public string Id, Family;
    public float Points;
    public FontStyle Style;
    public int? Fill, Ink;
    public int Radius, Shadow;
}

public partial class Launcher {
    DesktopOptions desktop;
    string DesktopPath { get { return Path.Combine(Path.GetDirectoryName(file),"desktop-options.xml"); } }
    readonly Label usage = new Label { TextAlign=ContentAlignment.MiddleCenter, AutoEllipsis=true };
    readonly Timer usageTimer = new Timer { Interval=3000 };
    bool restoring, sampling;
    int footerSpace;

    void SetupDesktop(ContextMenuStrip trayMenu) {
        desktop=ReadLayout(DesktopPath,new DesktopOptions());
        Controls.Add(usage);
        usage.ContextMenuStrip=navigationMenu;
        usage.MouseDown+=DragWindow;
        foreach(var menu in new[]{navigationMenu,trayMenu}) {
            var screens=new ToolStripMenuItem("モニターに移動");
            var toggle=new ToolStripMenuItem("PC使用状況を表示");
            int first=menu==navigationMenu?1:0;
            menu.Items.Insert(first,screens);
            menu.Items.Insert(first+1,toggle);
            menu.Opening+=delegate {
                toggle.Checked=desktop.ShowUsage;
                ClearPartMenu(screens);
                foreach(Screen s in Screen.AllScreens) {
                    Screen target=s;
                    var item=new ToolStripMenuItem(s.DeviceName.Replace(@"\\.\","")+"  "+s.Bounds.Width+" × "+s.Bounds.Height+(s.Primary?"（メイン）":""));
                    item.Checked=Screen.FromControl(this).DeviceName==s.DeviceName;
                    item.Click+=delegate { Reveal(); PlaceDesktop(target,null); RememberDesktop(); };
                    screens.DropDownItems.Add(item);
                }
            };
            toggle.Click+=delegate {
                desktop.ShowUsage=!desktop.ShowUsage;
                UpdateFooter();
                if(!compact) RefreshList(false);
                WriteXml(DesktopPath,desktop);
            };
            var edit=new ToolStripMenuItem("パーツ別の外観");
            menu.Items.Insert(first+2,edit);
            edit.DropDownItems.Add("選択");
            edit.DropDownOpening+=delegate {
                ClearPartMenu(edit);
                AddPart(edit,"時計",clock);
                AddPart(edit,"日付",date);
                AddPart(edit,"今日・明日の予定",nearClockAgenda);
                AddPart(edit,"一覧",list);
                AddPart(edit,"メモ帳",memoInput);
                AddPart(edit,"天気",weatherPanel);
                AddPart(edit,"PC使用状況",usage);
                foreach(var pair in movableButtons)
                    if(pair.Key!=nearClockAgenda && !pair.Key.IsDisposed)
                        AddPart(edit,"ボタン  "+pair.Key.Text,pair.Key);
                foreach(Button b in shortcutButtons.Controls.OfType<Button>()) AddPart(edit,"ショートカット  "+b.Text,b);
            };
        }
        foreach(var menu in new[]{navigationMenu,shortcutMenu,clock.ContextMenuStrip,date.ContextMenuStrip}.Distinct()) {
            if(menu==null) continue;
            var current=menu;
            var edit=new ToolStripMenuItem("このパーツの外観");
            current.Items.Insert(current==navigationMenu?1:0,edit);
            current.Opening+=delegate { edit.Visible=PartKey(current.SourceControl)!=null; };
            edit.Click+=delegate { EditPart(current.SourceControl); };
        }
        usageTimer.Tick+=delegate { SampleUsage(); };
        Shown+=delegate {
            RestoreDesktop();
            UpdateFooter();
            ApplyParts();
        };
        ResizeEnd+=delegate { RememberDesktop(); };
        VisibleChanged+=delegate { UpdateFooter(); };
        Disposed+=delegate { usageTimer.Dispose(); };
    }
    static void ClearPartMenu(ToolStripMenuItem menu) {
        var items=menu.DropDownItems.Cast<ToolStripItem>().ToArray();
        menu.DropDownItems.Clear();
        foreach(var item in items) item.Dispose();
    }
    void AddPart(ToolStripMenuItem menu,string title,Control part) {
        if(part!=null) menu.DropDownItems.Add(title.Replace("&","&&"),null,delegate { Reveal(); EditPart(part); });
    }
    internal static Rectangle FitDesktop(Rectangle area,Size size,Point? offset) {
        int w=Math.Min(size.Width,area.Width),h=Math.Min(size.Height,area.Height);
        Point p=offset??new Point((area.Width-w)/2,(area.Height-h)/2);
        return new Rectangle(area.X+Math.Max(0,Math.Min(area.Width-w,p.X)),area.Y+Math.Max(0,Math.Min(area.Height-h,p.Y)),w,h);
    }
    void PlaceDesktop(Screen screen,Point? offset) {
        restoring=true;
        try { Bounds=FitDesktop(screen.WorkingArea,Size,offset); }
        finally { restoring=false; }
    }
    void RestoreDesktop() {
        if(desktop==null || IsDisposed) return;
        var target=Screen.AllScreens.FirstOrDefault(s=>s.DeviceName==desktop.Monitor);
        if(target!=null) PlaceDesktop(target,desktop.Offset);
        else if(desktop.Monitor!=null) PlaceDesktop(Screen.PrimaryScreen,null);
        else if(!Screen.FromControl(this).WorkingArea.Contains(Bounds)) PlaceDesktop(Screen.FromControl(this),null);
    }
    void RememberDesktop() {
        if(restoring || desktop==null || WindowState!=FormWindowState.Normal) return;
        var screen=Screen.FromControl(this);
        desktop.Monitor=screen.DeviceName;
        desktop.Offset=new Point(Left-screen.WorkingArea.Left,Top-screen.WorkingArea.Top);
        WriteXml(DesktopPath,desktop);
    }

    void UpdateFooter() {
        if(desktop==null || IsDisposed || Disposing) return;
        int gap=desktop.ShowUsage ? Math.Max(32,usage.Font.Height+12) : 0;
        if(!compact && (gap!=footerSpace || content.Bottom!=ClientSize.Height-20-gap)) {
            content.Height=Math.Max(0,ClientSize.Height-content.Top-20-gap);
            footerSpace=gap;
        }
        usage.Visible=desktop.ShowUsage && !compact;
        if(!compact && desktop.ShowUsage) {
            usage.Bounds=new Rectangle(26,ClientSize.Height-gap-10,Math.Max(1,ClientSize.Width-52),gap-2);
            usage.BringToFront();
        }
        bool run=Visible && usage.Visible && WindowState!=FormWindowState.Minimized;
        if(run && !usageTimer.Enabled && !sampling) { lastTotal=0; SampleUsage(); }
        usageTimer.Enabled=run;
    }
    [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out ulong idle,out ulong kernel,out ulong user);
    [StructLayout(LayoutKind.Sequential)]
    struct PhysicalMemory {
        public uint Length,Load;
        public ulong Total,Free,Page,PageFree,Virtual,VirtualFree,Extended;
    }
    [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref PhysicalMemory status);
    ulong lastTotal,lastIdle;
    internal static string CpuReading(ulong total,ulong idle,ref ulong previous,ref ulong previousIdle) {
        string result="—";
        if(previous!=0 && total>previous && idle>=previousIdle && idle-previousIdle<=total-previous)
            result=(100.0*(1.0-(double)(idle-previousIdle)/(total-previous))).ToString("0")+"%";
        previous=total; previousIdle=idle;
        return result;
    }
    void SampleUsage() {
        if(sampling || !usage.Visible) return;
        sampling=true;
        var worker=new System.ComponentModel.BackgroundWorker();
        worker.DoWork+=delegate(object sender,System.ComponentModel.DoWorkEventArgs e) {
            ulong idle,kernel,user;
            string cpu=GetSystemTimes(out idle,out kernel,out user)?CpuReading(kernel+user,idle,ref lastTotal,ref lastIdle):"—";
            var mem=new PhysicalMemory { Length=(uint)Marshal.SizeOf(typeof(PhysicalMemory)) };
            string ram=GlobalMemoryStatusEx(ref mem)?mem.Load+"%":"—";
            var disks=new List<string>();
            foreach(var drive in DriveInfo.GetDrives()) {
                try {
                    if(drive.DriveType==DriveType.Fixed && drive.IsReady)
                        disks.Add(drive.Name.TrimEnd('\\')+" "+(drive.AvailableFreeSpace/1073741824.0).ToString("0.0")+" GB");
                } catch(IOException) {} catch(UnauthorizedAccessException) {} catch(System.Security.SecurityException) {}
            }
            e.Result="CPU  "+cpu+"      メモリ  "+ram+"      空き容量  "+(disks.Count==0?"—":String.Join("   /   ",disks));
        };
        worker.RunWorkerCompleted+=delegate(object sender,System.ComponentModel.RunWorkerCompletedEventArgs e) {
            sampling=false;
            worker.Dispose();
            if(IsDisposed || Disposing) return;
            usage.Text=e.Error==null?(string)e.Result:"PC使用状況を取得できません";
            helpTips.SetToolTip(usage,usage.Text);
        };
        worker.RunWorkerAsync();
    }
    string PartKey(Control c) {
        if(c==null) return null;
        if(c==usage) return "usage";
        if(c==list) return "list";
        if(c==memoInput) return "memo";
        if(c==weatherPanel) return "weather";
        if(c==clock || c==date) return PartId((Label)c);
        var b=c as Button;
        string id;
        if(b!=null && movableButtons.TryGetValue(b,out id)) return "button:"+id;
        var entry=c.Tag as Entry;
        return entry==null?null:"shortcut:"+entry.StyleId;
    }
    PartStyle StyleFor(Control c) {
        if(desktop==null) return null;
        string key=PartKey(c);
        return desktop.Styles.Find(x=>x.Id==key);
    }
    static GraphicsPath PartPath(Rectangle r,int radius) {
        var path=new GraphicsPath();
        int d=Math.Min(Math.Min(r.Width,r.Height),2*radius);
        if(d<2) path.AddRectangle(r);
        else {
            path.AddArc(r.Left,r.Top,d,d,180,90);
            path.AddArc(r.Right-d,r.Top,d,d,270,90);
            path.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);
            path.AddArc(r.Left,r.Bottom-d,d,d,90,90);
            path.CloseFigure();
        }
        return path;
    }
    void DrawPartShadows(object sender,PaintEventArgs e) {
        var host=(Control)sender;
        foreach(Control c in host.Controls) {
            if(!c.Visible || c.Width<1 || c.Height<1) continue;
            var p=StyleFor(c);
            if(p==null || p.Shadow<=0) continue;
            var r=c.Bounds;
            var state=e.Graphics.Save();
            using(var face=PartPath(r,p.Radius)) e.Graphics.SetClip(face,CombineMode.Exclude);
            using(var brush=new SolidBrush(Color.FromArgb(42,Color.Black)))
                for(int i=1;i<=Math.Min(10,p.Shadow);i++) {
                    r.Offset(1,1);
                    using(var path=PartPath(r,p.Radius)) e.Graphics.FillPath(brush,path);
                }
            e.Graphics.Restore(state);
        }
    }
    void PartMoved(object sender,EventArgs e) {
        var c=(Control)sender;
        if(c.Parent!=null) c.Parent.Invalidate();
    }
    void PartResized(object sender,EventArgs e) {
        var c=(Control)sender;
        var p=StyleFor(c);
        if(p!=null && p.Radius>0 && c.Width>0 && c.Height>0) {
            using(var path=PartPath(c.ClientRectangle,p.Radius)) c.Region=new Region(path);
        } else c.Region=null;
        PartMoved(sender,e);
    }
    void ApplyPart(Control c,bool reset=false) {
        if(desktop==null || c==null || c.IsDisposed) return;
        var p=StyleFor(c);
        if(p==null && !reset) return;
        p=p??new PartStyle();
        bool isClock=c==clock || c==date;
        bool selected=c is Button && movableButtons.ContainsKey((Button)c) &&
            BaseId(movableButtons[(Button)c]).StartsWith("tab-") && c.Text==section;
        c.BackColor=selected?Accent:p.Fill.HasValue?Color.FromArgb(p.Fill.Value):(isClock?Color.Transparent:Surface);
        if(!isClock) {
            c.ForeColor=selected?ReadableOn(Accent):p.Ink.HasValue?Color.FromArgb(p.Ink.Value):TextColor;
            if(p.Family==null) c.Font=null;
            else if(c.Font.Name!=p.Family || Math.Abs(c.Font.Size-p.Points)>.01 || c.Font.Style!=p.Style)
                c.Font=new Font(p.Family,p.Points,p.Style);
        }
        if(c==list) list.ItemHeight=Math.Max(24,list.Font.Height+8);
        c.SizeChanged-=PartResized;
        c.LocationChanged-=PartMoved;
        if(p.Radius>0 || p.Shadow>0) {
            c.SizeChanged+=PartResized;
            c.LocationChanged+=PartMoved;
        }
        PartResized(c,EventArgs.Empty);
    }
    void ApplyParts() {
        if(desktop==null) return;
        usage.BackColor=Surface;
        usage.ForeColor=TextColor;
        foreach(var c in new Control[]{clock,date,list,memoInput,weatherPanel,usage}) ApplyPart(c);
        foreach(var b in movableButtons.Keys) ApplyPart(b);
        foreach(Button b in shortcutButtons.Controls.OfType<Button>()) ApplyPart(b);
        UpdateFooter();
    }

    void EditPart(Control c) {
        string id=PartKey(c);
        if(id==null || c.IsDisposed) return;
        bool isClock=c==clock || c==date;
        var old=StyleFor(c)??new PartStyle();
        var p=new PartStyle { Id=id,Fill=old.Fill,Ink=old.Ink,Family=old.Family,Points=old.Points,Style=old.Style };
        using(var d=new Form { Text="このパーツの外観",ClientSize=new Size(356,290),StartPosition=FormStartPosition.CenterParent,
            FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false,TopMost=TopMost }) {
            var font=new Button { Text=isClock?"文字・色・レイヤー設定を開く":"フォントを選ぶ",Bounds=new Rectangle(18,16,320,36) };
            var fill=new Button { Text="背景色",Bounds=new Rectangle(18,62,154,34) };
            var ink=new Button { Text="文字色",Bounds=new Rectangle(184,62,154,34),Enabled=!isClock };
            font.Click+=delegate {
                if(isClock) { d.Close(); EditClockPart((Label)c); return; }
                using(var f=new FontDialog { Font=c.Font,MinSize=6,MaxSize=48,FontMustExist=true })
                    if(f.ShowDialog(d)==DialogResult.OK) {
                        p.Family=f.Font.Name;p.Points=f.Font.Size;p.Style=f.Font.Style;
                        font.Text=p.Family+"  "+p.Points+" pt";
                    }
            };
            foreach(var button in new[]{fill,ink}) {
                var target=button;
                button.Click+=delegate {
                    using(var picker=new ColorDialog { Color=target==fill?c.BackColor:c.ForeColor,FullOpen=true })
                        if(picker.ShowDialog(d)==DialogResult.OK) {
                            if(target==fill) p.Fill=picker.Color.ToArgb(); else p.Ink=picker.Color.ToArgb();
                            target.BackColor=picker.Color;target.ForeColor=ReadableOn(picker.Color);
                        }
                };
            }
            var radius=new NumericUpDown { Bounds=new Rectangle(200,112,138,28),Maximum=60,Value=old.Radius };
            var shadow=new NumericUpDown { Bounds=new Rectangle(200,150,138,28),Maximum=10,Value=old.Shadow };
            var reset=new Button { Text="外観をリセット",Bounds=new Rectangle(18,234,120,36) };
            var save=new Button { Text="保存",Bounds=new Rectangle(148,234,82,36) };
            var cancel=new Button { Text="キャンセル",Bounds=new Rectangle(238,234,100,36),DialogResult=DialogResult.Cancel };
            d.CancelButton=cancel;
            d.Controls.AddRange(new Control[]{font,fill,ink,radius,shadow,reset,save,cancel,
                new Label { Text="角丸（px）",Bounds=new Rectangle(18,114,170,28) },
                new Label { Text="影（0 でオフ）",Bounds=new Rectangle(18,152,170,28) },
                new Label { Text=isClock?"文字設定は別画面で保存されます。":"選択中のタブは強調色で表示します。",Bounds=new Rectangle(18,192,320,36) }});
            EventHandler commit=delegate(object sender,EventArgs e) {
                var entry=c.Tag as Entry;
                if(entry!=null && String.IsNullOrEmpty(entry.StyleId)) {
                    entry.StyleId=Guid.NewGuid().ToString("N");
                    if(!Save()) { entry.StyleId=null;return; }
                    p.Id=PartKey(c);
                }
                p.Radius=(int)radius.Value;p.Shadow=(int)shadow.Value;
                var prior=desktop.Styles;
                desktop.Styles=prior.Where(x=>x.Id!=p.Id).ToList();
                if(sender==save) desktop.Styles.Add(p);
                if(!WriteXml(DesktopPath,desktop)) { desktop.Styles=prior;return; }
                ApplyPart(c,true);
                UpdateFooter();
                Invalidate(true);
                d.Close();
            };
            save.Click+=commit;reset.Click+=commit;
            d.ShowDialog(this);
        }
    }
}
