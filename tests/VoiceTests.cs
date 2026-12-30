using System;
using System.IO;
using System.Collections.Generic;
using System.Xml.Serialization;
class VoiceTests {
    static void Check(bool ok){if(!ok) throw new Exception("Voice rule check failed");}
    static void Main(){
        string dir=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString())).FullName;
        Check(Launcher.LegacyVoices(dir).Count==0);
        foreach(var name in new[]{"shift-card.wav","shift-end.wav"}) File.WriteAllText(Path.Combine(dir,name),"");
        var rules=Launcher.LegacyVoices(dir);
        Check(rules.Count==4);
        var day=new DateTime(2026,12,28);
        var entries=new[]{new Entry{Title="遅番",When=day}};
        var late=rules[3];late.Days=2;
        DateTime night=day.AddDays(1).AddMinutes(30);
        Check(late.Due(night,true,entries)&&!late.Due(night,false,entries));
        Check(!late.Due(night.AddMinutes(1),true,entries));
        Check(rules[2].Due(day.AddMinutes(945),true,entries));
        entries[0].Title="早番";
        Check(!late.Due(night,true,entries));
        Check(rules[0].Due(day.AddMinutes(980),true,entries)&&rules[1].Due(day.AddMinutes(990),true,entries));
        var standard=new VoiceRule{Days=2};
        Check(standard.Due(day.AddHours(9),false,entries)&&!standard.Due(day.AddDays(1).AddHours(9),false,entries));
        standard.Enabled=false;Check(!standard.Due(day.AddHours(9),false,entries));
        var xml=new XmlSerializer(typeof(List<VoiceRule>));
        using(var s=new MemoryStream()){
            xml.Serialize(s,rules);s.Position=0;
            Check(((List<VoiceRule>)xml.Deserialize(s))[3].Yesterday);
        }
        Directory.Delete(dir,true);
    }
}