using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
class LayerTests {
    static void Check(bool ok,string message){ if(!ok)throw new Exception(message); }
    static void Add(LauncherPreferences prefs,string id,string layer){
        prefs.Copies.Add(new LayerCopy{Id=id,Source="tab-カレンダー"});
        prefs.Assignments.Add(new LayerAssignment{Id=id,Layer=layer});
    }
    const BindingFlags Private=BindingFlags.Instance|BindingFlags.NonPublic;
    [STAThread] static void Main(){
        using(var app=(Launcher)Activator.CreateInstance(typeof(Launcher),true)){
            var t=typeof(Launcher);
            var prefs=(LauncherPreferences)t.GetField("preferences",Private).GetValue(app);
            var buttons=(Dictionary<Button,string>)t.GetField("movableButtons",Private).GetValue(app);
            var first=prefs.Layers[0];
            prefs.Layers.Add(new LayerSpec{Name="other"});
            Add(prefs,"copy-a",first.Name);
            Add(prefs,"copy-b","other");
            Add(prefs,"copy-c","other");
            var sync=t.GetMethod("ReconcileLayerButtons",Private);
            sync.Invoke(app,null);sync.Invoke(app,null);
            Check(prefs.Copies.Count==1 && prefs.Copies[0].Id=="copy-b","preserve one other-layer copy");
            Check(buttons.Count(x=>x.Key.Text=="カレンダー")==2,"one per layer");
            prefs.Copies.Clear();
            sync.Invoke(app,null);
            Check(buttons.Count(x=>x.Key.Text=="カレンダー")==1,"stale button after load");
            var tab=buttons.Single(x=>x.Value=="tab-カレンダー").Key;
            var menu=tab.ContextMenuStrip;
            foreach(bool locked in new[]{false,true,false}){
                first.Locked=locked;
                menu.Show(tab,Point.Empty);
                var remove=menu.Items.Cast<ToolStripItem>().Single(x=>x.Text=="このボタンを配置から削除");
                Check(remove.Available && remove.Enabled!=locked,"delete menu availability");
                menu.Close();
            }
        }
    }
}