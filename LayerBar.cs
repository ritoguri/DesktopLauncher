using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

public partial class Launcher {
    private Panel layerBar;
    private FlowLayoutPanel layerTabs;
    private Label layerGrip, layerSizeGrip;
    private ToolStripMenuItem assignLayerMenu;
    private bool CanEditLayer(Button b) {
        string id; if(!movableButtons.TryGetValue(b,out id)) return true;
        return CanEditLayer(id);
    }
    private bool CanEditLayer(string id) {
        var layer = preferences.Layers.Find(x => x.Name == LayerOf(id));
        return layer == null || (!layer.Locked && (preferences.ShowAllLayers || layer.Name == preferences.ActiveLayer));
    }
    private void SetupLayerBar() {
        layerBar=new Panel { BorderStyle=BorderStyle.FixedSingle, BackColor=Surface };
        layerTabs=new FlowLayoutPanel { AutoScroll=true, WrapContents=true, Dock=DockStyle.Fill, Padding=new Padding(0) };
        layerGrip=new Label { Text="↔", Width=24, Dock=DockStyle.Left, TextAlign=ContentAlignment.MiddleCenter, Cursor=Cursors.SizeAll };
        layerSizeGrip=new Label { Text="◢", Width=20, Dock=DockStyle.Right, TextAlign=ContentAlignment.BottomRight, Cursor=Cursors.SizeNWSE };
        layerBar.Controls.Add(layerTabs); layerBar.Controls.Add(layerGrip); layerBar.Controls.Add(layerSizeGrip); Controls.Add(layerBar);
        WireLayerGrip(layerGrip,false); WireLayerGrip(layerSizeGrip,true);
        assignLayerMenu=new ToolStripMenuItem("所属レイヤーを変更"); navigationMenu.Items.Add(assignLayerMenu);
        navigationMenu.Opening+=delegate {
            var b=navigationMenu.SourceControl as Button; string id;
            assignLayerMenu.Visible=b!=null && movableButtons.TryGetValue(b,out id);
            assignLayerMenu.DropDownItems.Clear();
            if(!assignLayerMenu.Available)return;
            id=movableButtons[b];
            foreach(var layer in preferences.Layers) {
                string name=layer.Name; var item=new ToolStripMenuItem(name){Checked=LayerOf(id)==name};
                item.Click+=delegate { preferences.Assignments.RemoveAll(x=>x.Id==id); preferences.Assignments.Add(new LayerAssignment{Id=id,Layer=name}); SavePreferences(); RefreshLayerVisibility(); }; assignLayerMenu.DropDownItems.Add(item);
            }
        };
        RebuildLayerBar();
    }
    private void RefreshLayerVisibility() {
        ReconcileLayerButtons();
        foreach(var b in movableButtons.Keys)b.Visible=true;
        ApplyLayerBackground(); RefreshList(); RebuildLayerBar();
    }
    private void DeleteLayer(LayerSpec layer) {
        if(preferences.Layers.Count<=1){MessageBox.Show("最後のレイヤーは削除できません。");return;}
        var dest=preferences.Layers.First(x=>x!=layer);
        if(MessageBox.Show(layer.Name+"を削除し、パーツを"+dest.Name+"へ移しますか？","確認",MessageBoxButtons.YesNo)!=DialogResult.Yes)return;
        foreach(string id in movableButtons.Values.Concat(new[]{ClockLayerId}).ToArray()) if(LayerOf(id)==layer.Name){preferences.Assignments.RemoveAll(x=>x.Id==id);preferences.Assignments.Add(new LayerAssignment{Id=id,Layer=dest.Name});}
        preferences.Layers.Remove(layer);EnsureLayers();SavePreferences();RefreshLayerVisibility();
    }
    private void ResetLayer(LayerSpec layer) {
        if(MessageBox.Show(layer.Name+"の配置・サイズ・時計の外観を初期化しますか？","確認",MessageBoxButtons.YesNo)!=DialogResult.Yes)return;
        ReconcileLayerButtons();
        foreach(var pair in movableButtons.Where(x=>LayerOf(x.Value)==layer.Name)) { Action restore; if(restoreButtons.TryGetValue(pair.Key,out restore))restore(); buttonPlacements.RemoveAll(x=>x.Id==pair.Value); }
        layer.BackgroundOverride=null; ApplyLayerBackground();
        if(LayerOf(ClockLayerId)==layer.Name)preferences.Clock=new ClockPart();
        if(LayerOf(ClockLayerId)==layer.Name)preferences.Date=new ClockPart();
        WriteXml(ButtonPlacementFile,buttonPlacements);SavePreferences();ApplyButtonPlacements();RefreshLayerVisibility();
    }
    private void FitLayerBar() {
        if(compact)return;
        var r=preferences.LayerBarBounds;
        if(r.Width<100 || r.Height<35)r=new Rectangle(10,105,Math.Min(600,ClientSize.Width-20),76);
        int w=Math.Min(Math.Max(160,r.Width),ClientSize.Width), h=Math.Min(Math.Max(36,r.Height),ClientSize.Height);
        if(preferences.LayerBarCollapsed){w=Math.Min(w,160);h=38;}
        layerBar.Bounds=new Rectangle(Math.Max(0,Math.Min(r.X,ClientSize.Width-w)),Math.Max(0,Math.Min(r.Y,ClientSize.Height-h)),w,h);
        layerBar.BringToFront();
    }
    private void WireLayerGrip(Label grip,bool resize) {
        Point start=Point.Empty; Rectangle original=Rectangle.Empty;
        grip.MouseDown+=delegate(object sender,MouseEventArgs e){if(e.Button!=MouseButtons.Left)return;start=Cursor.Position;original=layerBar.Bounds;grip.Capture=true;};
        grip.MouseMove+=delegate(object sender,MouseEventArgs e){if(!grip.Capture||e.Button!=MouseButtons.Left)return;int dx=Cursor.Position.X-start.X,dy=Cursor.Position.Y-start.Y;var r=original;if(resize){r.Width=Math.Max(160,Math.Min(ClientSize.Width-r.X,r.Width+dx));r.Height=Math.Max(36,Math.Min(ClientSize.Height-r.Y,r.Height+dy));}else{r.X=Math.Max(0,Math.Min(ClientSize.Width-r.Width,r.X+dx));r.Y=Math.Max(0,Math.Min(ClientSize.Height-r.Height,r.Y+dy));}layerBar.Bounds=r;};
        grip.MouseUp+=delegate {if(!grip.Capture)return;grip.Capture=false;var r=layerBar.Bounds;if(preferences.LayerBarCollapsed){var old=preferences.LayerBarBounds;if(old.Width>=160){r.Width=old.Width;r.Height=old.Height;}}preferences.LayerBarBounds=r;SavePreferences();};
    }
    private void RebuildLayerBar() {
        if(layerBar==null)return; EnsureLayers();
        while(layerTabs.Controls.Count>0)layerTabs.Controls[0].Dispose();
        layerBar.BackColor=Surface;layerGrip.ForeColor=layerSizeGrip.ForeColor=TextColor;
        Action<string,Action,bool> add=delegate(string label,Action click,bool active){var b=new Button{Text=label,AutoSize=true,Height=30,FlatStyle=FlatStyle.Flat,BackColor=active?Accent:Surface,ForeColor=active?ReadableOn(Accent):TextColor,Margin=new Padding(2)};b.FlatAppearance.BorderColor=Accent;b.Click+=delegate{click();};layerTabs.Controls.Add(b);};
        add(preferences.LayerBarCollapsed?"展開":"−",delegate{preferences.LayerBarCollapsed=!preferences.LayerBarCollapsed;SavePreferences();RebuildLayerBar();},false);
        if(!preferences.LayerBarCollapsed){
            foreach(var layer in preferences.Layers){var l=layer;add(l.Name+(l.Hidden?" (非表示)":""),delegate{preferences.ActiveLayer=l.Name;l.Hidden=false;preferences.ShowAllLayers=false;SavePreferences();RefreshLayerVisibility();},l.Name==preferences.ActiveLayer);}
            add("＋",delegate{int n=1;while(preferences.Layers.Any(x=>x.Name=="レイヤー"+n))n++;var l=new LayerSpec{Name="レイヤー"+n};preferences.Layers.Add(l);preferences.ActiveLayer=l.Name;l.Hidden=false;preferences.ShowAllLayers=false;SavePreferences();RefreshLayerVisibility();},false);
            var current=preferences.Layers.Find(x=>x.Name==preferences.ActiveLayer);
            add(current.Hidden?"表示":"非表示",delegate{current.Hidden=!current.Hidden;SavePreferences();RefreshLayerVisibility();},false);
            add(current.Locked?"解除":"ロック",delegate{current.Locked=!current.Locked;SavePreferences();RebuildLayerBar();},false);
            add(preferences.ShowAllLayers?"個別表示":"全表示",delegate{preferences.ShowAllLayers=!preferences.ShowAllLayers;SavePreferences();RefreshLayerVisibility();},false);
            add("ボタン追加",delegate{AddLayerButton(current);},false);
            add("管理",delegate{EditLayers();},false);
            foreach(Button tab in layerTabs.Controls.OfType<Button>()) { var target=preferences.Layers.Find(x=>tab.Text==x.Name || tab.Text==x.Name+" (非表示)"); if(target==null)continue; var menu=new ContextMenuStrip(); menu.Items.Add("ボタンを追加",null,delegate{AddLayerButton(target);}); menu.Items.Add("背景設定",null,delegate{EditLayerBackground(target);}); menu.Items.Add("デフォルトに戻す",null,delegate{ResetLayer(target);}); menu.Items.Add("レイヤーを削除",null,delegate{DeleteLayer(target);}); tab.ContextMenuStrip=menu; tab.Disposed+=delegate{menu.Dispose();}; }
        }
        FitLayerBar();layerBar.Visible=!compact;
    }
}
