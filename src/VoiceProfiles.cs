using System;
using System.Collections.Generic;
using System.Linq;

namespace Yichuang {
public partial class Desktop {
    public sealed class VoiceProfile {
        public int Engine,Super,Moss,Speed=100,Pause=300,Volume=100,Style;
        internal VoiceProfile Copy(){return (VoiceProfile)MemberwiseClone();}
        internal void Normalize(){
            if(Engine<0||Engine>2)Engine=0;
            if(Super<0||Super>Supertonic.Names.Length)Super=0;
            if(Moss<0||Moss>=ReadEngine.Voices.Length)Moss=0;
            if(Speed<70||Speed>200)Speed=100;
            if(Pause<0||Pause>1200)Pause=300;
            if(Volume<0||Volume>100)Volume=100;
            if(Style<0||Style>=Styles.Length)Style=Styles.Length-1;
        }
    }
    public sealed class VoiceBook {
        public VoiceProfile Default=new VoiceProfile();
        public Dictionary<string,VoiceProfile> Overrides=new Dictionary<string,VoiceProfile>();
        public List<string> Favorites=new List<string>();
        internal static VoiceBook Load(Preferences p){
            var book=p.Reader??new VoiceBook();
            if(p.Reader==null||book.Default==null){
                int index=p.SuperSpeed>=0&&p.SuperSpeed<Supertonic.Speeds.Length?p.SuperSpeed:1;
                book.Default=new VoiceProfile{Super=p.SuperVoice,Moss=p.ReadVoice,Speed=(int)Math.Round(100*Supertonic.Speeds[index]),Style=index==1?0:Styles.Length-1};
            }
            book.Default.Normalize();book.Default.Engine=0;
            if(book.Overrides==null)book.Overrides=new Dictionary<string,VoiceProfile>();
            foreach(var code in book.Overrides.Keys.ToArray()){
                var value=book.Overrides[code];
                if(value==null||!VoiceCodes.Contains(code)||code=="")book.Overrides.Remove(code);
                else {value.Normalize();if(code=="zh"&&value.Engine==1)value.Engine=0;}
            }
            if(book.Favorites==null)book.Favorites=new List<string>();
            return book;
        }
        internal VoiceProfile For(string code){
            VoiceProfile profile;return Overrides.TryGetValue(code,out profile)?profile:Default;
        }
    }
    static readonly string[] VoiceCodes=new[]{"","zh"}.Concat(Supertonic.Codes.Skip(1)).ToArray();
    static readonly string[] VoiceLanguages=new[]{"全局默认","中文"}.Concat(Supertonic.Languages.Skip(1)).ToArray();
    static readonly string[] Styles={"自然","温柔","沉稳","清晰","播报","讲解","轻快","自定义"};
    static readonly int[] StyleSpeeds={100,90,85,95,110,90,120};
    static readonly int[] StylePauses={300,400,450,350,200,550,150};
    VoiceBook voiceBook;
    // Explicit language choices take precedence over the default routing policy.
    ReadPack Route(string code,VoiceProfile profile,bool? fallback=null){
        int mode=profile.Engine==0?Pick("ReadMode"):profile.Engine;
        if(mode==1)return ReadPack.Super;
        return code=="zh"||mode==2||(fallback??UseMossFallback())?ReadPack.Moss:ReadPack.Super;
    }
    ReadEngine.Line MakeLine(string part,string code,VoiceProfile profile,ReadPack pack){
        string voice=pack==ReadPack.Super?Supertonic.VoiceFor(profile.Super,code):ReadEngine.PickVoice(part,code=="ja"?"日语":null,profile.Moss);
        return new ReadEngine.Line{Pack=pack,Text=part,Lang=code,Voice=voice,Folder=FolderFor(pack),
            Speed=profile.Speed/100f,Volume=profile.Volume,Pause=profile.Pause};
    }
    internal IEnumerable<ReadEngine.Line> Plan(string text,string targetLanguage,bool preview){
        bool fallback=!preview&&Pick("ReadMode")==0&&UseMossFallback();
        foreach(string part in Supertonic.Chunks(text,"auto")){
            string code=Supertonic.Detect(part,targetLanguage,Pick("ReadLang"));
            var profile=preview?voiceBook.Default:voiceBook.For(code);
            yield return MakeLine(part,code,profile,preview?managed:Route(code,profile,fallback));
        }
    }
}
}
