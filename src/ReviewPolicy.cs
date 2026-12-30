using System;
using System.Text.RegularExpressions;

// Shared by the UI and the recognizer. Do not turn arbitrary code-switching
// (e.g. 打开 Word) into an English command, or guess a particular product.
internal static class ReviewPolicy {
    static readonly Regex Words=new Regex(@"^[a-zA-Z][a-zA-Z'’-]{0,23}(?: [a-zA-Z][a-zA-Z'’-]{0,19}){0,2}$");
    static readonly Regex Mixed=new Regex(@"^(?:open|close|launch|start|run|save|read|show|play|use|find) *[\u3400-\u9fff]{1,4}$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    static readonly Regex Command=new Regex(@"^(?:open|close|launch|start|run|save|read|show|play|use|find) ",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    static readonly char[] Stops=".!?,。！？".ToCharArray();
    internal static string Token(string value){
        if(string.IsNullOrWhiteSpace(value)||value.Length>60)return null;
        string t=value.Trim().TrimEnd(Stops);
        return Words.IsMatch(t)||Mixed.IsMatch(t)?t:null;
    }
    internal static bool IsMixed(string token){return token!=null&&Mixed.IsMatch(token);}
    internal static bool IsCommand(string token){return token!=null&&(Command.IsMatch(token)||IsMixed(token));}
    internal static bool EnglishLead(string text){
        return !string.IsNullOrWhiteSpace(text)&&text.Length<=240&&Regex.IsMatch(text,@"^[a-zA-Z][a-zA-Z0-9 ,.!?'’-]*$");
    }
    internal static bool Eligible(string token,long ms,int strategy,bool context){
        if(strategy==0||token==null||ms<80||ms>(strategy==2?4200:3000))return false;
        return strategy==2||token.Split(' ').Length<=2||IsCommand(token)||context;
    }
    internal static string Candidate(string heard,string other){
        string token=Token(other);
        if(heard==null||token==null||IsMixed(token)||string.Equals(heard,token,StringComparison.OrdinalIgnoreCase))return null;
        if(IsCommand(heard)){
            string prefix=Regex.Match(heard,"^[A-Za-z]+").Value+" ";
            if(!token.StartsWith(prefix,StringComparison.OrdinalIgnoreCase))return null;
        }else if(heard.IndexOf(' ')<0&&token.IndexOf(' ')>=0)return null;
        return token;
    }
}
