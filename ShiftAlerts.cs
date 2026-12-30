using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows.Forms;
using System.Drawing;
using System.Xml.Serialization;
using System.Reflection;
using System.Threading;
using System.Runtime.InteropServices;

public class VoiceRule {
    public string Id=Guid.NewGuid().ToString("N"), Name="通知", Kind="標準通知音", Message="", Audio="", Keyword="", Legacy="";
    public bool Enabled=true, Calendar, Yesterday;
    public int Minute=540, Days=127, Volume=60;
    public override string ToString(){
        return (Enabled?"":"[停止] ")+String.Format("{0:00}:{1:00}  ",Minute/60,Minute%60)+Name;
    }
    public bool Due(DateTime now, bool connected, IEnumerable<Entry> events) {
        if(!Enabled || now.Hour*60+now.Minute!=Minute) return false;
        DateTime day=now.Date.AddDays(Calendar && Yesterday?-1:0);
        if((Days & (1<<(int)day.DayOfWeek))==0) return false;
        if(!Calendar) return true;
        if(!connected || String.IsNullOrWhiteSpace(Keyword)) return false;
        var titles=events.Where(e=>e.When.Date==day && !e.Continues && !String.IsNullOrEmpty(e.Title)).Select(e=>e.Title);
        if(Legacy!="" && titles.Any(t=>t.Contains("早番")) && titles.Any(t=>t.Contains("遅番"))) return false;
        return titles.Any(t=>t.IndexOf(Keyword,StringComparison.OrdinalIgnoreCase)>=0);
    }
}

public partial class Launcher {
    private bool shiftAudioBusy;
    private List<VoiceRule> voiceRules;
    private readonly Queue<VoiceRule> voiceQueue=new Queue<VoiceRule>();
    private readonly HashSet<string> voiceSeen=new HashSet<string>();
    private string VoicePath {get{return Path.Combine(Path.GetDirectoryName(file),"voice-rules.xml");}}
    private void SaveVoices(List<VoiceRule> rules){
        Directory.CreateDirectory(Path.GetDirectoryName(file));
        string tmp=VoicePath+".tmp";
        using(var stream=File.Create(tmp)) new XmlSerializer(typeof(List<VoiceRule>)).Serialize(stream,rules);
        if(File.Exists(VoicePath)) File.Replace(tmp,VoicePath,null); else File.Move(tmp,VoicePath);
    }
    public static List<VoiceRule> LegacyVoices(string root){
        var list=new List<VoiceRule>();
        foreach(bool early in new[]{true,false}) foreach(bool card in new[]{true,false}){
            string wav=Path.Combine(root,card?"shift-card.wav":"shift-end.wav");
            if(!File.Exists(wav)) continue;
            string key=early?"早番":"遅番";
            string id=(card?"card":"end")+(early?"early":"late");
            list.Add(new VoiceRule{Id=id,Legacy=id,Name=key+(card?" タイムカード":" 終業"),Keyword=key,
                Calendar=true,Yesterday=!early&&!card,Minute=early?(card?980:990):(card?945:30),Kind="音声ファイル",Audio=wav});
        }
        return list;
    }
    private void LoadVoices(){
        if(voiceRules!=null)return;
        voiceRules=new List<VoiceRule>();
        try {
            if(File.Exists(VoicePath)){
                using(var f=File.OpenRead(VoicePath))voiceRules=(List<VoiceRule>)new XmlSerializer(typeof(List<VoiceRule>)).Deserialize(f);
            } else {
                voiceRules=LegacyVoices(AppDomain.CurrentDomain.BaseDirectory);
                if(voiceRules.Count>0)SaveVoices(voiceRules);
            }
        }catch(Exception e){tray.ShowBalloonTip(6000,Text,"音声通知の設定を確認してください。"+e.Message,ToolTipIcon.Warning);}
    }
    private void CheckShiftEndAlert(){
        if(exiting)return;
        LoadVoices();
        var now=DateTime.Now;
        string stamp=now.ToString("yyyyMMddHHmm",System.Globalization.CultureInfo.InvariantCulture);
        foreach(var rule in voiceRules){
            if(!rule.Due(now,!String.IsNullOrEmpty(googleUrl),googleEntries)) continue;
            string key=stamp+"-"+rule.Id;
            if(!voiceSeen.Add(key))continue;
            try{
                string dir=Path.GetDirectoryName(file);
                Directory.CreateDirectory(dir);
                string mark=Path.Combine(dir,"voice-"+Path.GetFileName(rule.Id)+".last");
                if(File.Exists(mark)&&File.ReadAllText(mark)==stamp)continue;
                File.WriteAllText(mark,stamp);
            }catch(IOException){}catch(UnauthorizedAccessException){}
            voiceQueue.Enqueue(rule);
        }
        PlayNextVoice();
    }
    private void PlayNextVoice(){
        if(exiting||shiftAudioBusy||voiceQueue.Count==0)return;
        var rule=voiceQueue.Dequeue();
        shiftAudioBusy=true;
        RunVoice(rule,delegate(string error){
            shiftAudioBusy=false;
            if(exiting){Close();return;}
            if(error!=null)tray.ShowBalloonTip(6000,rule.Name,error,ToolTipIcon.Warning);
            PlayNextVoice();
        });
    }
    private void RunVoice(VoiceRule rule,Action<string> done){
        var thread=new Thread(delegate(){
            string error=null;
            try { if(rule.Volume>0)PlayVoice(rule); }
            catch(Exception ex){error=ex.GetBaseException().Message;}
            try{BeginInvoke((Action)delegate{done(error);});}catch(InvalidOperationException){}
        });
        thread.IsBackground=true;
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }
    private static void PlayVoice(VoiceRule rule){
        if(rule.Kind=="標準通知音"){
            using(var s=new MemoryStream())using(var w=new BinaryWriter(s)){
                const int n=22050;
                w.Write(0x46464952);w.Write(36+n*2);w.Write(0x45564157);w.Write(0x20746D66);
                w.Write(16);w.Write((short)1);w.Write((short)1);w.Write(n);w.Write(n*2);
                w.Write((short)2);w.Write((short)16);w.Write(0x61746164);w.Write(n*2);
                for(int i=0;i<n;i++){
                    double t=(double)i/n, u=t<0.32?t:t-0.32;
                    w.Write((short)(180*rule.Volume*Math.Sin(2*Math.PI*(t<0.32?784:988)*u)*Math.Min(1,u*100)*Math.Exp(-9*u)));
                }
                w.Flush();s.Position=0;
                using(var player=new System.Media.SoundPlayer(s))player.PlaySync();
            }
        }else if(rule.Kind=="読み上げ"){
            var t=Type.GetTypeFromProgID("SAPI.SpVoice",true);
            object voice=Activator.CreateInstance(t);
            try{
                t.InvokeMember("Volume",BindingFlags.SetProperty,null,voice,new object[]{rule.Volume});
                object tokens=t.InvokeMember("GetVoices",BindingFlags.InvokeMethod,null,voice,new object[]{"Language=411",""});
                if(Convert.ToInt32(tokens.GetType().InvokeMember("Count",BindingFlags.GetProperty,null,tokens,null))>0){
                    object jp=tokens.GetType().InvokeMember("Item",BindingFlags.InvokeMethod|BindingFlags.GetProperty,null,tokens,new object[]{0});
                    t.InvokeMember("Voice",BindingFlags.SetProperty,null,voice,new object[]{jp});
                }
                t.InvokeMember("Speak",BindingFlags.InvokeMethod,null,voice,new object[]{rule.Message,16});
            }finally{Marshal.ReleaseComObject(voice);}
        }else{
            if(!File.Exists(rule.Audio))throw new IOException("音声ファイルが見つかりません。音声通知設定で選び直してください。");
            new VoiceMedia().Play(rule);
        }
    }
    // The v40 updater compiles without WPF references. Load desktop media support at runtime.
    private sealed class VoiceMedia {
        bool ended,opened,failed;
        public void Failed(object sender,EventArgs args){failed=true;}
        public void Play(VoiceRule r){
            Type t=Type.GetType("System.Windows.Media.MediaPlayer, PresentationCore, Version=4.0.0.0, Culture=neutral, PublicKeyToken=31bf3856ad364e35",true);
            object p=Activator.CreateInstance(t);
            try {
                t.GetEvent("MediaOpened").AddEventHandler(p,new EventHandler(delegate{opened=true;}));
                t.GetEvent("MediaEnded").AddEventHandler(p,new EventHandler(delegate{ended=true;}));
                var ev=t.GetEvent("MediaFailed");
                ev.AddEventHandler(p,Delegate.CreateDelegate(ev.EventHandlerType,this,GetType().GetMethod("Failed")));
                t.GetMethod("Open").Invoke(p,new object[]{new Uri(r.Audio,UriKind.Absolute)});
                t.GetProperty("Volume").SetValue(p,r.Volume/100.0,null);
                t.GetMethod("Play").Invoke(p,null);
                var timer=System.Diagnostics.Stopwatch.StartNew();
                while(!ended&&!failed&&timer.Elapsed.TotalSeconds<(opened?120:12)){
                    Application.DoEvents();Thread.Sleep(20);
                }
                if(failed||!opened)throw new IOException("音声を再生できません。WAVまたはMP3を確認してください。");
            } finally {t.GetMethod("Close").Invoke(p,null);}
        }
    }
    private void VoiceSettings(){
        LoadVoices();
        using(var d=new Form{Text="音声通知設定",Icon=Icon,Font=new Font("Yu Gothic UI",10),ClientSize=new Size(510,370),StartPosition=FormStartPosition.CenterParent,TopMost=TopMost,FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false}){
            var list=new ListBox{Left=18,Top=48,Width=474,Height=249,HorizontalScrollbar=true};
            d.Controls.Add(new Label{Text="アプリの起動中に通知します。ダブルクリックで編集できます。",AutoSize=true,Left=18,Top=15});
            d.Controls.Add(list);
            Action refresh=delegate{list.Items.Clear();foreach(var r in voiceRules)list.Items.Add(r);};
            refresh();
            Action<VoiceRule> change=delegate(VoiceRule old){
                var next=new List<VoiceRule>(voiceRules);
                var r=EditVoice(old??new VoiceRule());
                if(r==null)return;
                if(old==null)next.Add(r);else next[next.IndexOf(old)]=r;
                try{SaveVoices(next);voiceRules=next;refresh();list.SelectedItem=r;}catch(Exception e){MessageBox.Show(d,e.Message);}
            };
            var add=new Button{Text="追加",Left=18,Top=310,Width=105,Height=38};
            var edit=new Button{Text="編集",Left=132,Top=310,Width=105,Height=38};
            var del=new Button{Text="削除",Left=246,Top=310,Width=105,Height=38};
            var close=new Button{Text="閉じる",Left=387,Top=310,Width=105,Height=38,DialogResult=DialogResult.Cancel};
            d.Controls.AddRange(new Control[]{add,edit,del,close});d.CancelButton=close;
            add.Click+=delegate{change(null);};
            edit.Click+=delegate{if(list.SelectedIndex>=0)change((VoiceRule)list.SelectedItem);};
            list.DoubleClick+=delegate{edit.PerformClick();};
            del.Click+=delegate{
                if(list.SelectedIndex<0||MessageBox.Show(d,"この通知設定を削除しますか？ 元の音声ファイルは残ります。","音声通知",MessageBoxButtons.YesNo)!=DialogResult.Yes)return;
                var next=new List<VoiceRule>(voiceRules);next.RemoveAt(list.SelectedIndex);
                try{SaveVoices(next);voiceRules=next;refresh();}catch(Exception e){MessageBox.Show(d,e.Message);}
            };
            d.ShowDialog(this);
        }
    }
    private VoiceRule EditVoice(VoiceRule r){
        using(var d=new Form{Text="音声通知の編集",Icon=Icon,Font=new Font("Yu Gothic UI",10),ClientSize=new Size(548,554),StartPosition=FormStartPosition.CenterParent,TopMost=TopMost,FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false}){
            Action<string,int> label=delegate(string s,int y){d.Controls.Add(new Label{Text=s,Left=16,Top=y+4,AutoSize=true});};
            label("通知名",18);label("時刻",60);label("曜日",103);label("通知方法",147);label("読み上げ文",190);label("音声ファイル",258);label("音量（％）",303);label("キーワード",388);
            var name=new TextBox{Text=r.Name,Left=126,Top=18,Width=270,MaxLength=60};
            var on=new CheckBox{Text="有効",Checked=r.Enabled,Left=420,Top=18};
            var time=new DateTimePicker{Left=126,Top=60,Width=110,Format=DateTimePickerFormat.Custom,CustomFormat="HH:mm",ShowUpDown=true,Value=DateTime.Today.AddMinutes(r.Minute)};
            var days=new CheckBox[7];
            for(int i=0;i<7;i++){
                days[i]=new CheckBox{Text="日月火水木金土"[i].ToString(),Checked=(r.Days&(1<<i))!=0,Left=126+i*57,Top=103,Width=56};
                d.Controls.Add(days[i]);
            }
            var kind=new ComboBox{Left=126,Top=147,Width=220,DropDownStyle=ComboBoxStyle.DropDownList};
            kind.Items.AddRange(new[]{"標準通知音","読み上げ","音声ファイル"});kind.SelectedItem=r.Kind;
            var msg=new TextBox{Left=126,Top=190,Width=400,Height=55,Text=r.Message,Multiline=true,MaxLength=300,ScrollBars=ScrollBars.Vertical};
            var audio=new TextBox{Left=126,Top=258,Width=314,ReadOnly=true,Text=r.Audio};
            var browse=new Button{Text="参照…",Left=445,Top=256,Width=82,Height=31};
            var vol=new NumericUpDown{Left=126,Top=303,Width=85,Value=r.Volume};
            var preview=new Button{Text="試聴",Top=301,Left=227,Width=117,Height=32};
            var cal=new CheckBox{Text="Googleカレンダーの予定名に含む場合のみ通知",Left=126,Top=347,Width=400,Checked=r.Calendar};
            var key=new TextBox{Left=126,Top=388,Width=400,Text=r.Keyword};
            var prev=new CheckBox{Left=126,Top=423,Width=410,Text="前日の予定と曜日で判定（深夜の通知用）",Checked=r.Yesterday};
            var hint=new Label{Text="カレンダー連動にはGoogle連携が必要です。ファイル再生は最大2分です。",Left=16,Top=460,Width=525,Height=28,Font=new Font("Yu Gothic UI",9)};
            var save=new Button{Text="保存",Left=283,Top=499,Width=115,Height=38};
            var cancel=new Button{Text="キャンセル",Left=410,Top=499,Width=116,Height=38,DialogResult=DialogResult.Cancel};
            d.Controls.AddRange(new Control[]{name,on,time,kind,msg,audio,browse,vol,preview,cal,key,prev,hint,save,cancel});
            d.CancelButton=cancel;
            Action sync=delegate{msg.Enabled=kind.SelectedIndex==1;audio.Enabled=browse.Enabled=kind.SelectedIndex==2;key.Enabled=prev.Enabled=cal.Checked;};
            kind.SelectedIndexChanged+=delegate{sync();};cal.CheckedChanged+=delegate{sync();};sync();
            browse.Click+=delegate{using(var f=new OpenFileDialog{Filter="音声ファイル (*.wav;*.mp3)|*.wav;*.mp3",CheckFileExists=true})if(f.ShowDialog(d)==DialogResult.OK)audio.Text=f.FileName;};
            Func<bool,VoiceRule> read=delegate(bool test){
                int mask=0;for(int i=0;i<7;i++)if(days[i].Checked)mask|=1<<i;
                if(!test&&(name.Text.Trim()==""||mask==0||(cal.Checked&&key.Text.Trim()==""))){MessageBox.Show(d,"通知名、曜日、連動時のキーワードを確認してください。");return null;}
                if(test||on.Checked){
                    if(kind.SelectedIndex==1&&msg.Text.Trim()==""){MessageBox.Show(d,"読み上げる文章を入力してください。");return null;}
                    if(kind.SelectedIndex==2&&!File.Exists(audio.Text)){MessageBox.Show(d,"WAVまたはMP3を選択してください。");return null;}
                }
                return new VoiceRule{Id=r.Id,Name=name.Text.Trim(),Enabled=on.Checked,Minute=time.Value.Hour*60+time.Value.Minute,Days=mask,Kind=kind.Text,Message=msg.Text.Trim(),Audio=audio.Text,Volume=(int)vol.Value,Calendar=cal.Checked,Yesterday=prev.Checked,Keyword=key.Text.Trim(),Legacy=r.Keyword==key.Text.Trim()?r.Legacy:""};
            };
            preview.Click+=delegate{
                var sample=read(true);if(sample==null)return;
                preview.Enabled=false;preview.Text="再生中…";
                RunVoice(sample,delegate(string error){
                    if(d.IsDisposed)return;
                    preview.Enabled=true;preview.Text="試聴";if(error!=null)MessageBox.Show(d,error);
                });
            };
            VoiceRule result=null;
            save.Click+=delegate{result=read(false);if(result!=null)d.DialogResult=DialogResult.OK;};
            return d.ShowDialog(this)==DialogResult.OK?result:null;
        }
    }
}
