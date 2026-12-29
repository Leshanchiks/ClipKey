using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Diagnostics;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.Wave;
partial class Clip{
 // Loopback захватывает дерево процессов, включая дочерние процессы игры.
 [ComImport,Guid("72A22D78-CDE4-431D-B8CC-843A71199B6D"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
 public interface IOperation{void GetActivateResult(out int hr,[MarshalAs(UnmanagedType.IUnknown)]out object device);}
 [ComVisible(true),Guid("41D949AB-9862-444A-80F6-C261334DA5EB"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
 public interface ICompleted{void ActivateCompleted(IOperation op);}
 [ComVisible(true),Guid("94EA2B94-E9CC-49E0-C0FF-EE64CA8F5B90"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
 public interface IAgile{}
 [ComVisible(true),ClassInterface(ClassInterfaceType.None)]
 public class Completion:ICompleted,IAgile{
 public ManualResetEvent ready=new ManualResetEvent(false);
 public int result=-1;public object device;
 public void ActivateCompleted(IOperation op){try{op.GetActivateResult(out result,out device);}finally{ready.Set();}}
 }
 [StructLayout(LayoutKind.Sequential)]struct Blob{public long type;public int size;public IntPtr data;}
 [DllImport("Mmdevapi.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
 static extern int ActivateAudioInterfaceAsync(string id,ref Guid iid,ref Blob options,ICompleted cb,out IOperation operation);
 class ProcessAudio:IDisposable{
 volatile bool stop;
 Thread worker;
 Track track;
 int pid;bool exclude;
 public ProcessAudio(Track t,int id,bool except){track=t;pid=id;exclude=except;}
 public void Start(){worker=new Thread(Pump){IsBackground=true};worker.Start();}
 void Pump(){
 IntPtr data=Marshal.AllocHGlobal(12);
 try{
 Marshal.Copy(new int[]{1,pid,exclude?1:0},0,data,3);
 var blob=new Blob{type=65,size=12,data=data};
 var iid=new Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2");var cb=new Completion();IOperation op;
 Marshal.ThrowExceptionForHR(ActivateAudioInterfaceAsync(@"VAD\Process_Loopback",ref iid,ref blob,cb,out op));
 while(!cb.ready.WaitOne(50)){if(stop)return;}
 Marshal.ThrowExceptionForHR(cb.result);
 using(var client=(AudioClient)Activator.CreateInstance(typeof(AudioClient),System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Public,null,new object[]{cb.device},null)){
 client.Initialize(AudioClientShareMode.Shared,(AudioClientStreamFlags)0x20000,200000,0,new WaveFormat(48000,16,2),Guid.Empty);
 var reader=client.AudioCaptureClient;
 byte[] buffer=new byte[38400];client.Start();
 while(!stop){
 if(reader.GetNextPacketSize()==0){Thread.Sleep(6);continue;}
 int frames;AudioClientBufferFlags flags;
 IntPtr ptr=reader.GetBuffer(out frames,out flags);
 try{
 int len=frames*4;if(buffer.Length<len)buffer=new byte[len];
 if((flags&AudioClientBufferFlags.Silent)!=0||ptr==IntPtr.Zero)Array.Clear(buffer,0,len);else Marshal.Copy(ptr,buffer,0,len);
 track.Write(buffer,len);
 }finally{reader.ReleaseBuffer(frames);}
 }
 client.Stop();
 }
 }catch(Exception e){if(!stop){track.failed=true;Debug.WriteLine(e);}}
 finally{Marshal.FreeHGlobal(data);}
 }
 public void Dispose(){stop=true;if(worker!=null)worker.Join(1500);}
 }
 int Discord(){
 int pid=0;long earliest=long.MaxValue;
 foreach(var p in Process.GetProcessesByName("Discord"))using(p)try{if(p.StartTime.Ticks<earliest){earliest=p.StartTime.Ticks;pid=p.Id;}}catch{}
 if(pid==0)throw new Exception("Discord не запущен.");
 return pid;
 }
 string Mix(string v,string path,bool hevc,Track system,Track mic,bool separate){
 bool sys=system.HasData(),voiceOk=mic.HasData();
 string args="-i "+Quote(v)+(sys?" -i "+Quote(system.file):"")+(voiceOk?" -i "+Quote(mic.file):"")+" -map 0:v";
 if(sys&&voiceOk){
 string graph="[1:a]adelay="+system.offset+":all=1[s];[2:a]adelay="+mic.offset+":all=1,pan=stereo|c0=c0|c1=c0[m];";
 if(separate)graph+="[s]asplit[sys][sg];[m]asplit[mic][mg];[sg][mg]";else graph+="[s][m]";
 args+=" -filter_complex "+Quote(graph+"amix=inputs=2:duration=longest:weights='0.76 1':normalize=0,alimiter=limit=0.96:level=0:latency=1[mix]")+" -map [mix] -c:a aac -b:a 160k";
 if(separate)args+=" -map [sys] -map [mic] -metadata:s:a:0 handler_name=Mix -metadata:s:a:1 handler_name=Game -metadata:s:a:2 handler_name=Mic -disposition:a:0 default -disposition:a:1 0 -disposition:a:2 0";
 }else if(sys||voiceOk){
 long delay=(sys?system:mic).offset;
 args+=" -map 1:a "+(delay<100?"-c:a copy":"-af adelay="+delay+":all=1 -c:a aac -b:a 128k");
 }
 return args+" -c:v copy "+(hevc?"-tag:v hvc1 ":"")+"-movflags +faststart -f mp4 "+Quote(path);
 }
}
