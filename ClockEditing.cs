using System;
using System.Drawing;
using System.Windows.Forms;

public class ClockPart {
    public Rectangle Bounds;
    public string FontName;
    public float FontSize;
    public int ColorArgb;
    public bool CustomColor;
}
public partial class Launcher {
    private ClockPart Part(Label l) { return l==clock ? preferences.Clock : preferences.Date; }
    private string PartId(Label l) { return l==clock ? "clock-widget" : "date-widget"; }
    private void ApplyClockSettings() {
        if(preferences==null || preferences.Layers.Count==0) return;
        foreach(Label l in new[]{clock,date}) {
            var p=Part(l); var r=p.Bounds;
            if(compact || r.Width<=0) r=l==clock ? new Rectangle(22,10,compact?230:300,64) : new Rectangle(27,78,compact?225:280,25);
            r.Width=Math.Max(1,Math.Min(r.Width,ClientSize.Width)); r.Height=Math.Max(1,Math.Min(r.Height,ClientSize.Height));
            r.X=Math.Max(0,Math.Min(r.X,ClientSize.Width-r.Width)); r.Y=Math.Max(0,Math.Min(r.Y,ClientSize.Height-r.Height));
            l.Bounds=r;
            float size=p.FontSize>0?p.FontSize:(l==clock?34:10);
            if(compact) size=Math.Min(size,l==clock?34:10);
            string name=String.IsNullOrEmpty(p.FontName)?preferences.FontName:p.FontName;
            if(l.Font.Name!=name || Math.Abs(l.Font.Size-size)>.1f) l.Font=new Font(name,size);
            l.ForeColor=p.CustomColor?Color.FromArgb(p.ColorArgb):(l==clock?Accent:TextColor);
            var layer=preferences.Layers.Find(x=>x.Name==LayerOf(PartId(l)));
            l.Visible=compact || LayerVisible(PartId(l));
        }
        if(!compact) foreach(var layer in preferences.Layers) {
            foreach(var b in movableButtons) if(LayerOf(b.Value)==layer.Name && b.Key.Visible) b.Key.BringToFront();
            foreach(Label l in new[]{clock,date}) if(LayerOf(PartId(l))==layer.Name && l.Visible) l.BringToFront();
        }
        if(layerBar!=null)layerBar.BringToFront();
    }
    private void SetupClockEditing() {
        foreach(Label l in new[]{clock,date}) {
            var label=l; Point start=Point.Empty; Rectangle original=Rectangle.Empty,target=Rectangle.Empty; bool resize=false, dragging=false; float font=0;
            label.Paint+=delegate(object sender,PaintEventArgs e){if(arrangingShortcuts)using(var pen=new Pen(label.ForeColor)){e.Graphics.DrawRectangle(pen,0,0,label.Width-1,label.Height-1);e.Graphics.DrawLine(pen,label.Width-12,label.Height-1,label.Width-1,label.Height-12);}};
            label.MouseDown+=delegate(object sender,MouseEventArgs e){if(!arrangingShortcuts||compact){DragWindow(sender,e);return;} var layer=preferences.Layers.Find(x=>x.Name==LayerOf(PartId(label)));if(e.Button!=MouseButtons.Left || (layer!=null&&(layer.Locked||layer.Name!=preferences.ActiveLayer)))return;start=Cursor.Position;original=target=label.Bounds;resize=e.X>=label.Width-15&&e.Y>=label.Height-15;font=label.Font.Size;dragging=true;label.Capture=true;};
            label.MouseMove+=delegate(object sender,MouseEventArgs e){if(!arrangingShortcuts)return;label.Cursor=e.X>=label.Width-15&&e.Y>=label.Height-15?Cursors.SizeNWSE:Cursors.SizeAll;if(!dragging)return;int dx=Cursor.Position.X-start.X,dy=Cursor.Position.Y-start.Y;target=original;if(resize){target.Width=Math.Max(30,Math.Min(ClientSize.Width-original.X,original.Width+dx));target.Height=Math.Max(18,Math.Min(ClientSize.Height-original.Y,original.Height+dy));}else{target.X=Math.Max(0,Math.Min(ClientSize.Width-target.Width,original.X+dx));target.Y=Math.Max(0,Math.Min(ClientSize.Height-target.Height,original.Y+dy));}ShowPlacementGuide(this,target,true);};
            label.MouseUp+=delegate(object sender,MouseEventArgs e){if(!dragging)return;dragging=false;label.Capture=false;ClearPlacementGuide();var p=Part(label);p.Bounds=target;if(resize)p.FontSize=Math.Max(6,Math.Min(160,font*Math.Min((float)target.Width/original.Width,(float)target.Height/original.Height)));SavePreferences();ApplyClockSettings();};
            label.MouseCaptureChanged+=delegate{if(dragging&&!label.Capture){dragging=false;ClearPlacementGuide();}};
            var menu=new ContextMenuStrip();menu.Items.Add("配置を変える／確定",null,delegate{if(!compact){SetShortcutArrangement(!arrangingShortcuts);label.Invalidate();}});menu.Items.Add("文字・色・レイヤー設定",null,delegate{EditClockPart(label);});label.ContextMenuStrip=menu;
        }
    }
    private void EditClockPart(Label label) {
        using(var d=new Form{Text=label==clock?"時計設定":"日付設定",Width=360,Height=260,StartPosition=FormStartPosition.CenterParent,TopMost=TopMost}) {
            var p=Part(label);var panel=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,Padding=new Padding(12),WrapContents=false};d.Controls.Add(panel);
            var choose=new Button{Text="フォント・サイズ",AutoSize=true};var color=new Button{Text="文字色",AutoSize=true};var layers=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Width=250};foreach(var l in preferences.Layers)layers.Items.Add(l.Name);layers.SelectedItem=LayerOf(PartId(label));
            string name=label.Font.Name;float size=label.Font.Size;Color selected=label.ForeColor;bool custom=p.CustomColor;
            choose.Click+=delegate{using(var f=new FontDialog{Font=new Font(name,size),MinSize=6,MaxSize=160})if(f.ShowDialog(d)==DialogResult.OK){name=f.Font.Name;size=f.Font.Size;choose.Text=name+" "+size;}};
            color.Click+=delegate{using(var c=new ColorDialog{Color=selected})if(c.ShowDialog(d)==DialogResult.OK){selected=c.Color;custom=true;}};
            var save=new Button{Text="保存",AutoSize=true};save.Click+=delegate{p.FontName=name;p.FontSize=size;p.CustomColor=custom;p.ColorArgb=selected.ToArgb();if(layers.SelectedItem!=null){string id=PartId(label);preferences.Assignments.RemoveAll(x=>x.Id==id);preferences.Assignments.Add(new LayerAssignment{Id=id,Layer=(string)layers.SelectedItem});}SavePreferences();ApplyClockSettings();d.Close();};
            var reset=new Button{Text="初期位置・文字に戻す",AutoSize=true};reset.Click+=delegate{if(label==clock)preferences.Clock=new ClockPart();else preferences.Date=new ClockPart();SavePreferences();ApplyClockSettings();d.Close();};
            panel.Controls.AddRange(new Control[]{choose,color,new Label{Text="所属レイヤー",AutoSize=true},layers,save,reset});d.ShowDialog(this);
        }
    }
}
