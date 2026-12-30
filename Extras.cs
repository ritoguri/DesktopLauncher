using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Microsoft.Win32;

public class LauncherPreferences {
    public bool Pinned;
    public ClockPart Clock = new ClockPart();
    public ClockPart Date = new ClockPart();
    public string ActiveLayer;
    public bool ShowAllLayers;
    public List<string> RemovedButtons = new List<string>(); public bool AutoUpdate; public bool Snap = true; public List<LayerCopy> Copies = new List<LayerCopy>();
    public Rectangle LayerBarBounds;
    public bool LayerBarCollapsed;
    public int Opacity = 100;
    public string FontName = "Yu Gothic UI";
    public float FontSize = 10;
    public List<LayerSpec> Layers = new List<LayerSpec>();
    public List<LayerAssignment> Assignments = new List<LayerAssignment>();
}
public class LayerSpec { public string Name; public bool Hidden; public bool Locked; public Appearance BackgroundOverride; }
public class LayerAssignment { public string Id; public string Layer; }
public class LayoutSnapshot {
    public Size WindowSize;
    public List<ButtonPlacement> Buttons;
    public Point PaneLocation;
    public Size PaneSize;
    public LauncherPreferences Preferences;
}
public partial class Launcher {
    private LauncherPreferences preferences = new LauncherPreferences();
    private string PreferencesFile { get { return Path.Combine(Path.GetDirectoryName(file), "preferences-v15.xml"); } }
    private string LayoutFolder { get { return Path.Combine(Path.GetDirectoryName(file), "layouts"); } }
    private Button pinButton;
    private Rectangle PaneTarget(Size requested) {
        Size size = FitPane(requested, true), limit = FitPane(Size.Empty, true);
        Point pointer = Cursor.Position;
        return new Rectangle(Math.Max(0, Math.Min(paneDragLocation.X + pointer.X - paneDragStart.X, limit.Width - size.Width)), Math.Max(0, Math.Min(paneDragLocation.Y + pointer.Y - paneDragStart.Y, limit.Height - size.Height)), size.Width, size.Height);
    }
    private void SavePreferences() { WriteXml(PreferencesFile, preferences); }
    private void SetupExtras(ContextMenuStrip menu, Button pin) {
        pinButton = pin;
        preferences = ReadLayout(PreferencesFile, new LauncherPreferences());
        EnsureLayers();
        SanitizeLayoutData();
        SetupLayerBar(); SetupV19(menu);
        SetupUpdateHistory(menu);
        Shown += delegate { BeginInvoke(new MethodInvoker(ShowNewChanges)); CheckUpdate(false); };
        ApplyTypography();
        TopMost = preferences.Pinned; pin.Text = TopMost ? "固定解除" : "前面固定";
        foreach (ContextMenuStrip m in new[] { menu, navigationMenu }) {
            m.Items.Add("表示・起動設定", null, delegate { Reveal(); EditPreferences(); });
            m.Items.Add("レイアウト保存・切替", null, delegate { Reveal(); EditLayouts(); });
            m.Items.Add("時計・日付設定", null, delegate { Reveal(); EditClockPart(clock); });
            m.Items.Add("レイヤー管理", null, delegate { Reveal(); EditLayers(); });
            m.Items.Add("音声通知設定", null, delegate { VoiceSettings(); });
            m.Items.Add("最新版を確認 (GitHub)", null, delegate { CheckUpdate(true); });
            var auto=new ToolStripMenuItem("完全自動更新") { Checked=preferences.AutoUpdate, CheckOnClick=true }; auto.Click+=delegate{preferences.AutoUpdate=auto.Checked;SavePreferences();}; m.Opening+=delegate{auto.Checked=preferences.AutoUpdate;};m.Items.Add(auto);
        }
    }
    private void ApplyTypography() {
        Opacity = Math.Max(30, Math.Min(100, preferences.Opacity)) / 100.0;
        if (Font.Name != preferences.FontName || Math.Abs(Font.Size - preferences.FontSize) > .1f) Font = new Font(preferences.FontName, Math.Max(8, Math.Min(18, preferences.FontSize)));
        ApplyClockSettings();
    }
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private void EditPreferences() {
        using (var d = new Form { Text="表示・起動設定", Width=420, Height=280, StartPosition=FormStartPosition.CenterParent, TopMost=TopMost }) {
            var panel = new FlowLayoutPanel { Dock=DockStyle.Fill, FlowDirection=FlowDirection.TopDown, WrapContents=false, Padding=new Padding(12) }; d.Controls.Add(panel);
            var startup = new CheckBox { Text="Windows起動時に自動起動", AutoSize=true };
            using (var k=Registry.CurrentUser.OpenSubKey(RunKey)) startup.Checked=k!=null && k.GetValue("DesktopLauncher")!=null;
            var pinned = new CheckBox { Text="最前面表示", AutoSize=true, Checked=TopMost };
            var opacity = new NumericUpDown { Minimum=30, Maximum=100, Value=Math.Max(30,Math.Min(100,preferences.Opacity)) };
            var font = new Button { Text="フォントを選択", AutoSize=true }; string name=preferences.FontName; float size=preferences.FontSize;
            font.Click += delegate { using(var f=new FontDialog { Font=new Font(name,size), MinSize=8, MaxSize=18 }) if(f.ShowDialog(d)==DialogResult.OK) { name=f.Font.Name; size=f.Font.Size; font.Text=name+" "+size; } };
            var save=new Button { Text="保存", AutoSize=true };
            save.Click += delegate { try { using(var k=Registry.CurrentUser.CreateSubKey(RunKey)) { if(startup.Checked) k.SetValue("DesktopLauncher", "\""+Application.ExecutablePath+"\""); else k.DeleteValue("DesktopLauncher",false); } preferences.Pinned=pinned.Checked; preferences.Opacity=(int)opacity.Value; preferences.FontName=name; preferences.FontSize=size; TopMost=pinned.Checked; pinButton.Text=TopMost?"固定解除":"前面固定"; ApplyTypography(); SavePreferences(); d.Close(); } catch(Exception ex) { MessageBox.Show(ex.Message); } };
            panel.Controls.AddRange(new Control[]{startup,pinned,new Label{Text="透明度 (%)",AutoSize=true},opacity,font,save}); d.ShowDialog(this);
        }
    }
    private void EditLayouts() {
        if(compact || arrangingShortcuts) { MessageBox.Show("一覧を開き、配置を確定してから操作してください。"); return; }
        Directory.CreateDirectory(LayoutFolder);
        using(var d=new Form{Text="レイアウト保存・切替",Width=440,Height=220,StartPosition=FormStartPosition.CenterParent,TopMost=TopMost}) {
            var p=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,Padding=new Padding(12)}; d.Controls.Add(p);
            var names=new ComboBox{Width=360}; names.Items.AddRange(Directory.GetFiles(LayoutFolder,"*.xml").Select(x=>Path.GetFileNameWithoutExtension(x)).ToArray());
            var save=new Button{Text="現在の配置を保存",AutoSize=true}; var load=new Button{Text="選択した配置に切替",AutoSize=true};
            Func<string> path=delegate { string n=names.Text.Trim(); if(n.Length==0 || n.IndexOfAny(Path.GetInvalidFileNameChars())>=0 || n=="." || n=="..") return null; return Path.Combine(LayoutFolder,n+".xml"); };
            save.Click+=delegate { string f=path(); if(f==null)return; if(File.Exists(f)&&MessageBox.Show("上書きしますか？","確認",MessageBoxButtons.YesNo)!=DialogResult.Yes)return; if(WriteXml(f,new LayoutSnapshot{WindowSize=ClientSize,Buttons=buttonPlacements,PaneLocation=paneLocation,PaneSize=paneSize,Preferences=preferences}))d.Close(); };
            load.Click+=delegate { string f=path(); if(f==null||!File.Exists(f))return; var x=ReadLayout<LayoutSnapshot>(f,null); if(x==null||x.Buttons==null||x.Preferences==null)return; foreach(var restore in restoreButtons.Values)restore(); buttonPlacements=x.Buttons; paneLocation=x.PaneLocation; paneSize=x.PaneSize; preferences=x.Preferences; EnsureLayers(); ReconcileLayerButtons(); ClientSize=x.WindowSize; WriteXml(ButtonPlacementFile,buttonPlacements); WriteXml(PaneLocationFile,paneLocation); WriteXml(PaneSizeFile,paneSize); SavePreferences(); TopMost=preferences.Pinned; pinButton.Text=TopMost?"固定解除":"前面固定"; ApplyTypography(); ApplyButtonPlacements(); RefreshList(); RebuildLayerBar(); d.Close(); };
            p.Controls.AddRange(new Control[]{new Label{Text="レイアウト名を入力または選択",AutoSize=true},names,save,load}); d.ShowDialog(this);
        }
    }
    private void EnsureLayers() { preferences.Assignments.RemoveAll(a=>a.Id=="date-widget"); if(preferences.Layers.Count==0)preferences.Layers.Add(new LayerSpec{Name="レイヤー1"}); if(!preferences.Layers.Any(x=>x.Name==preferences.ActiveLayer)) preferences.ActiveLayer=preferences.Layers[0].Name; }
    private string LayerOf(string id) { var a=preferences.Assignments.Find(x=>x.Id==id); return a==null||!preferences.Layers.Any(x=>x.Name==a.Layer)?preferences.Layers[0].Name:a.Layer; }
    private static readonly string[] ActionButtonIds = { "add", "edit", "done", "delete", "google", "refresh", "agenda", "arrange" };
    private static readonly string[] HeaderButtonIds = { "clock-mode", "pin", "appearance", "hide", "agenda-widget" };
    private bool IsPanelManagedId(string id) { return id != null && (id.StartsWith("tab-", StringComparison.Ordinal) || ActionButtonIds.Contains(id)); }
    private bool IsCopyBlockedId(string id) { string b = id == null ? null : BaseId(id); return b != null && (ActionButtonIds.Contains(b) || HeaderButtonIds.Contains(b)); }
    // A tab can have one independent placement on each layer.
    public static bool RemoveDuplicateTabs(LauncherPreferences prefs) {
        var seen = new HashSet<Tuple<string,string>>();
        var names = new HashSet<string>(prefs.Layers.Select(l=>l.Name));
        return prefs.Copies.RemoveAll(c=>{
            if(c.Source==null || !c.Source.StartsWith("tab-",StringComparison.Ordinal))return false;
            var dest=prefs.Assignments.Find(x=>x.Id==c.Id);
            if(dest==null || !names.Contains(dest.Layer))return true;
            var original=prefs.Assignments.Find(x=>x.Id==c.Source);
            string layer=original!=null && names.Contains(original.Layer)?original.Layer:prefs.Layers[0].Name;
            if(layer==dest.Layer && !prefs.RemovedButtons.Contains(c.Source))return true;
            return !seen.Add(Tuple.Create(dest.Layer,c.Source));
        })>0;
    }
    private void ReconcileLayerButtons(){
        SanitizeLayoutData();
        var valid=new HashSet<string>(preferences.Copies.Select(c=>c.Id));
        foreach(var pair in movableButtons.Where(x=>x.Value.StartsWith("copy-")).ToArray()){
            var c=preferences.Copies.Find(x=>x.Id==pair.Value);
            if(c!=null && pair.Key.Tag as string==c.Source)continue;
            movableButtons.Remove(pair.Key);
            restoreButtons.Remove(pair.Key);
            pair.Key.Dispose();
        }
        if(buttonPlacements.RemoveAll(p=>p.Id!=null && p.Id.StartsWith("copy-") && !valid.Contains(p.Id))>0)
            WriteXml(ButtonPlacementFile,buttonPlacements);
        foreach(var c in preferences.Copies)CreateCopy(c);
    }
    private void SanitizeLayoutData() {
        bool dirty = preferences.Copies.RemoveAll(c => IsCopyBlockedId(c.Source)) > 0;
        dirty |= RemoveDuplicateTabs(preferences);
        dirty |= preferences.Assignments.RemoveAll(a => a.Id != null && a.Id.StartsWith("copy-", StringComparison.Ordinal) && !preferences.Copies.Any(c => c.Id == a.Id)) > 0;
        dirty |= preferences.Assignments.RemoveAll(a => !preferences.Layers.Any(l => l.Name == a.Layer)) > 0;
        if (dirty) SavePreferences();
    }
    private bool SameLayer(Button a, Button b) { return !movableButtons.ContainsKey(a)||!movableButtons.ContainsKey(b)||LayerOf(movableButtons[a])==LayerOf(movableButtons[b]); }
    private bool LayerVisible(string id) { var l=preferences.Layers.Find(x=>x.Name==LayerOf(id)); return l!=null && !l.Hidden && (preferences.ShowAllLayers || l.Name==preferences.ActiveLayer); }
    private bool ButtonAllowed(string id) { bool cal=section=="カレンダー", shortcuts=section==ShortcutSection; switch(BaseId(id)){case "add": return !cal && section!="メモ帳"; case "done": return section=="TODO"; case "edit": case "delete": return !shortcuts && section!="メモ帳"; case "google": case "refresh": case "agenda": return cal; case "arrange": return !cal; default:return true;} }
    private void ApplyLayers() {
        if(compact || preferences.Layers.Count==0)return;
        foreach(var layer in preferences.Layers) foreach(var item in movableButtons.Where(x=>LayerOf(x.Value)==layer.Name)) { item.Key.Visible=!preferences.RemovedButtons.Contains(item.Value) && LayerVisible(item.Value) && ButtonAllowed(item.Value); if(item.Key.Visible)item.Key.BringToFront(); }
        ApplyClockSettings();
        if(layerBar!=null) layerBar.BringToFront();
    }
    private void EditLayers() {
        if(compact)return; EnsureLayers();
        using(var d=new Form{Text="レイヤー管理",Width=500,Height=390,StartPosition=FormStartPosition.CenterParent,TopMost=TopMost}) {
            var p=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,Padding=new Padding(12),WrapContents=false};d.Controls.Add(p);
            var layers=new ListBox{Width=440,Height=100}; var parts=new ComboBox{Width=440,DropDownStyle=ComboBoxStyle.DropDownList};
            var ids=movableButtons.ToList(); foreach(var x in ids)parts.Items.Add(x.Key.Text+" ("+x.Value+")"); parts.Items.Add("時計・日付"); parts.SelectedIndex=0;
            Action refresh=delegate { int i=layers.SelectedIndex; layers.Items.Clear(); foreach(var l in preferences.Layers)layers.Items.Add(l.Name+(l.Hidden?" [非表示]":"")); layers.SelectedIndex=Math.Max(0,Math.Min(i,layers.Items.Count-1)); };
            var row=new FlowLayoutPanel{AutoSize=true};
            Action<string,Action> add=delegate(string label,Action action){var b=new Button{Text=label,AutoSize=true};b.Click+=delegate{action();refresh();};row.Controls.Add(b);};
            add("＋追加",delegate{int n=1;while(preferences.Layers.Any(x=>x.Name=="レイヤー"+n))n++;preferences.Layers.Add(new LayerSpec{Name="レイヤー"+n});});
            add("上へ",delegate{int i=layers.SelectedIndex;if(i<preferences.Layers.Count-1){var l=preferences.Layers[i];preferences.Layers.RemoveAt(i);preferences.Layers.Insert(i+1,l);}});
            add("下へ",delegate{int i=layers.SelectedIndex;if(i>0){var l=preferences.Layers[i];preferences.Layers.RemoveAt(i);preferences.Layers.Insert(i-1,l);}});
            add("削除",delegate{DeleteLayer(preferences.Layers[layers.SelectedIndex]);});
            add("初期化",delegate{ResetLayer(preferences.Layers[layers.SelectedIndex]);});
            add("表示切替",delegate{var l=preferences.Layers[layers.SelectedIndex];l.Hidden=!l.Hidden;});
            var assign=new Button{Text="選択したパーツをこのレイヤーへ",AutoSize=true}; assign.Click+=delegate{if(parts.SelectedIndex<0)return;string id=parts.SelectedIndex==ids.Count?ClockLayerId:ids[parts.SelectedIndex].Value;preferences.Assignments.RemoveAll(x=>x.Id==id);preferences.Assignments.Add(new LayerAssignment{Id=id,Layer=preferences.Layers[layers.SelectedIndex].Name});};
            var close=new Button{Text="保存して閉じる",AutoSize=true};close.Click+=delegate{d.Close();};
            p.Controls.AddRange(new Control[]{new Label{Text="下の行ほど前面（ボタン対象）",AutoSize=true},layers,row,parts,assign,close});refresh();d.ShowDialog(this);ReconcileLayerButtons();SavePreferences(); foreach(var b in movableButtons.Keys)b.Visible=true;RefreshList();ApplyLayers();RebuildLayerBar();
        }
    }
}
