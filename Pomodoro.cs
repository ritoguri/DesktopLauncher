using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

public class PomodoroState {
    public int Focus=25, ShortBreak=5, LongBreak=15, Interval=4;
    public bool ShowBar=true, Sound=true, OnBreak, Long;
    public int Streak, Today, PausedSeconds;
    public DateTime Day, EndUtc;

    public bool Running { get { return EndUtc!=DateTime.MinValue; } }
    public string Phase { get { return !OnBreak?"集中":Long?"長休憩":"休憩"; } }
    public string ActionText { get { return Running?"一時停止":PausedSeconds>0?"再開":"開始"; } }
    public int Remaining(DateTime now) {
        if(Running) return (int)Math.Max(0,Math.Ceiling((EndUtc-now).TotalSeconds));
        return PausedSeconds>0?PausedSeconds:60*(!OnBreak?Focus:Long?LongBreak:ShortBreak);
    }
    public void Toggle(DateTime now) {
        int left=Remaining(now);
        if(Running) {
            if(left==0) return;
            PausedSeconds=left;
            EndUtc=DateTime.MinValue;
        } else {
            EndUtc=now.AddSeconds(left);
            PausedSeconds=0;
        }
    }
    public void Reset() {
        EndUtc=DateTime.MinValue;
        PausedSeconds=0;
    }
    public string Advance(DateTime now) {
        if(Day!=now.ToLocalTime().Date) { Day=now.ToLocalTime().Date; Today=0; }
        if(!Running || now<EndUtc) return null;
        string done=Phase;
        if(!OnBreak) {
            if(EndUtc.ToLocalTime().Date==Day) Today++;
            Long=++Streak>=Interval;
            if(Long) Streak=0;
        } else Long=false;
        OnBreak=!OnBreak;
        Reset();
        return done+"が終了しました。次は"+Phase+" "+Remaining(now)/60+"分です。「開始」で始められます。";
    }
}

public partial class Launcher {
    PomodoroState pomo;
    readonly Panel pomoBar=new Panel();
    readonly Label pomoTime=new Label { TextAlign=ContentAlignment.MiddleCenter,AutoEllipsis=true };
    readonly Button pomoStart=new Button();
    readonly Button pomoReset=new Button { Text="リセット" };
    readonly Button pomoOptions=new Button { Text="設定" };
    string PomoPath { get { return Path.Combine(Path.GetDirectoryName(file),"pomodoro.xml"); } }
    int PomoHeight { get { return pomo!=null && pomo.ShowBar?42:0; } }

    void SetupPomodoro(ContextMenuStrip trayMenu) {
        pomo=ReadLayout(PomoPath,new PomodoroState());
        pomoBar.Font=new Font("Yu Gothic UI",10);
        pomoBar.ContextMenuStrip=navigationMenu;
        pomoBar.Controls.AddRange(new Control[]{pomoTime,pomoStart,pomoReset,pomoOptions});
        Controls.Add(pomoBar);
        pomoTime.MouseDown+=DragWindow;
        pomoStart.Click+=delegate { TogglePomo(); };
        pomoReset.Click+=delegate { ResetPomo(); };
        pomoOptions.Click+=delegate { EditPomo(); };
        foreach(var menu in new[]{navigationMenu,trayMenu}) {
            var root=new ToolStripMenuItem("ポモドーロ");
            var display=new ToolStripMenuItem("タイマーを表示");
            var play=new ToolStripMenuItem();
            root.DropDownItems.Add(display);
            root.DropDownItems.Add(play);
            root.DropDownItems.Add("現在のタイマーをリセット",null,delegate { ResetPomo(); });
            root.DropDownItems.Add("時間・通知音の設定",null,delegate { Reveal(); EditPomo(); });
            root.DropDownOpening+=delegate {
                display.Checked=pomo.ShowBar;
                play.Text=pomo.Phase+"を"+pomo.ActionText+"  "+PomoClock();
            };
            play.Click+=delegate { TogglePomo(); };
            display.Click+=delegate {
                pomo.ShowBar=!pomo.ShowBar;
                WriteXml(PomoPath,pomo);
                UpdateFooter();
                if(!compact) RefreshList();
            };
            menu.Items.Insert(menu==navigationMenu?1:0,root);
        }
        Shown+=delegate { TickPomo(); };
        timer.Tick+=delegate { TickPomo(); };
    }
    string PomoClock() {
        int left=pomo.Remaining(DateTime.UtcNow);
        return (left/60).ToString("00")+":"+(left%60).ToString("00");
    }
    void LayoutPomo() {
        if(pomo==null) return;
        pomoBar.Visible=pomo.ShowBar;
        if(!pomo.ShowBar) return;
        int width=Math.Max(1,ClientSize.Width-40);
        pomoBar.SetBounds(20,ClientSize.Height-PomoHeight-6,width,38);
        pomoTime.SetBounds(0,0,width-222,38);
        pomoStart.SetBounds(width-220,2,82,34);
        pomoReset.SetBounds(width-134,2,76,34);
        pomoOptions.SetBounds(width-54,2,54,34);
        pomoBar.BackColor=Surface;
        pomoBar.ForeColor=TextColor;
        foreach(var b in new[]{pomoStart,pomoReset,pomoOptions}) {
            b.FlatStyle=FlatStyle.Flat;
            b.FlatAppearance.BorderSize=0;
            b.BackColor=b==pomoStart?Accent:Surface;
            b.ForeColor=b==pomoStart?ReadableOn(Accent):TextColor;
        }
        pomoBar.BringToFront();
        RenderPomo();
    }
    void RenderPomo() {
        pomoTime.Text=pomo.Phase+"  "+PomoClock()+"   今日 "+pomo.Today+"回";
        pomoStart.Text=pomo.ActionText;
        pomoReset.Enabled=pomo.Running || pomo.PausedSeconds>0;
    }
    bool TickPomo() {
        string message=pomo.Advance(DateTime.UtcNow);
        RenderPomo();
        if(message==null) return false;
        WriteXml(PomoPath,pomo);
        tray.ShowBalloonTip(9000,"ポモドーロ",message,ToolTipIcon.Info);
        if(pomo.Sound) System.Media.SystemSounds.Asterisk.Play();
        return true;
    }
    void TogglePomo() {
        if(TickPomo()) return;
        pomo.Toggle(DateTime.UtcNow);
        WriteXml(PomoPath,pomo);
        RenderPomo();
    }
    void ResetPomo() {
        if(TickPomo()) return;
        pomo.Reset();
        WriteXml(PomoPath,pomo);
        RenderPomo();
    }
    void EditPomo() {
        using(var d=new Form { Text="ポモドーロ設定",ClientSize=new Size(360,310),TopMost=TopMost,
            Font=pomoBar.Font,StartPosition=FormStartPosition.CenterParent,FormBorderStyle=FormBorderStyle.FixedDialog,
            MaximizeBox=false,MinimizeBox=false }) {
            var labels=new[]{"集中（分）","休憩（分）","長い休憩（分）","長い休憩までの集中回数"};
            var values=new[]{pomo.Focus,pomo.ShortBreak,pomo.LongBreak,pomo.Interval};
            var inputs=new NumericUpDown[4];
            for(int i=0;i<4;i++) {
                int y=16+i*38;
                d.Controls.Add(new Label { Text=labels[i],Bounds=new Rectangle(16,y,225,29) });
                inputs[i]=new NumericUpDown { Minimum=1,Maximum=i==3?20:180,Value=values[i],Bounds=new Rectangle(248,y,94,30) };
                d.Controls.Add(inputs[i]);
            }
            var sound=new CheckBox { Text="終了時に通知音を鳴らす",Checked=pomo.Sound,Bounds=new Rectangle(16,168,320,28) };
            var hint=new Label { Text="計測中・一時停止中の残り時間は維持します。\n各区間は「開始」で始まります。",Bounds=new Rectangle(16,203,330,51) };
            var save=new Button { Text="保存",Bounds=new Rectangle(140,260,90,34),DialogResult=DialogResult.OK };
            var cancel=new Button { Text="キャンセル",Bounds=new Rectangle(235,260,108,34),DialogResult=DialogResult.Cancel };
            d.Controls.AddRange(new Control[]{sound,hint,save,cancel});
            d.CancelButton=cancel;
            if(d.ShowDialog(this)!=DialogResult.OK) return;
            pomo.Focus=(int)inputs[0].Value;
            pomo.ShortBreak=(int)inputs[1].Value;
            pomo.LongBreak=(int)inputs[2].Value;
            pomo.Interval=(int)inputs[3].Value;
            pomo.Sound=sound.Checked;
            WriteXml(PomoPath,pomo);
            RenderPomo();
        }
    }
}
