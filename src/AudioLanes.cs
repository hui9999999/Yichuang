using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Controls;

namespace Yichuang {
public partial class Desktop {
    bool AudioBoth{get{return Get<RadioButton>("SpeechBoth").IsChecked==true;}}
    // Separate workers keep independent capture clocks, VAD state and ASR buffers.
    // Only one pending read per stream, with both results consumed on the UI thread.
    sealed class AudioLane {
        internal readonly SpokenBuffer Turns=new SpokenBuffer();
        internal Process Child;
        internal Task<string> Packet;
        internal bool Ready,Mic,Review;
        internal string Status;
        internal DateTime UnclearUntil;
        internal long Offset;
        internal readonly ReviewWindow Context=new ReviewWindow();
        internal readonly Dictionary<int,SpeechLine> ReviewRows=new Dictionary<int,SpeechLine>();
        internal void Send(string command){
            try{if(!Child.HasExited)Child.StandardInput.WriteLine(command);}
            catch(IOException){}catch(InvalidOperationException){}
        }
        internal void Abort(){
            try{if(!Child.HasExited)Child.Kill();}catch(InvalidOperationException){}catch(Win32Exception){}
        }
    }
    readonly List<AudioLane> audioLanes=new List<AudioLane>();
    void SendSpeech(string command){foreach(var lane in audioLanes)lane.Send(command);}
    void OpenLane(string input,string code,SpeechModel model,int mode,string media){
        bool mic=input=="mic";
#if TESTING
        if(input!="file"&&liveSample!=null){
            media=AudioBoth?Path.Combine(Path.GetDirectoryName(liveSample),mic?"zh.wav":"en.wav"):liveSample;input=mic?"mic-replay":"replay";
        }
#endif
        var start=new ProcessStartInfo(Path.Combine(SpeechModel.Root,"Yichuang.Speech.exe"),input+" "+model.Id+" "+code+" "+mode){
            WorkingDirectory=SpeechModel.Root,UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true};
        bool review=mic&&speech.ReviewWords&&(code=="auto"||code=="en")&&(!Dialogue||AudioBoth||speech.LeftLanguage=="英语"||speech.RightLanguage=="英语");
        start.EnvironmentVariables["YICHUANG_WORD_REVIEW"]=review?"1":"0";
        if(mic){ConfigureMic(start);ConfigureEnglish(start,false);}
        if(input=="file")start.EnvironmentVariables["YICHUANG_FILE_NOISE"]=speech.FileNoise?"1":"0";
        if(input!="file")start.EnvironmentVariables["YICHUANG_PLAYBACK_GATE"]=playbackName;
        if(AudioBoth)start.EnvironmentVariables["YICHUANG_DUAL_INPUT"]="1";
        var lane=new AudioLane{Child=new Process{StartInfo=start},Mic=mic,Review=review};
        audioLanes.Add(lane);lane.Child.Start();lane.Child.BeginErrorReadLine();
        lane.Child.StandardInput.WriteLine(SpeechArg(model.Folder));lane.Child.StandardInput.WriteLine(SpeechArg(media));
        lane.Packet=lane.Child.StandardOutput.ReadLineAsync();
    }
    void AddSpeechLine(SpeechLine line){
        int at=speechRows.Count;
        if(AudioBoth)while(at>0&&speechRows[at-1].Start>line.Start)at--;
        speechRows.Insert(at,line);TrackTurn(line);SpeechRecordState();
        if(followSpeech&&Get<System.Windows.FrameworkElement>("Page8").IsVisible)Get<ListBox>("SpeechLines").ScrollIntoView(speechRows.Last());
    }
    void CloseLanes(){
        foreach(var lane in audioLanes){
            if(lane.Packet!=null)lane.Packet.ContinueWith(t=>{var ignored=t.Exception;},TaskContinuationOptions.OnlyOnFaulted);
            lane.Child.Dispose();
        }
        audioLanes.Clear();
    }
}
}
