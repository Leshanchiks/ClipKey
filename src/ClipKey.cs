using System.Linq;
using System.Drawing.Drawing2D;
using System;
using System.IO;
using System.Diagnostics;
using System.Windows.Forms;
using System.Drawing;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using NAudio.Wave;
using Microsoft.Win32;

public partial class Clip:Form {
 [DllImport("user32.dll")]static extern bool SetProcessDPIAware();
 [DllImport("user32.dll")]static extern bool RegisterHotKey(IntPtr h,int id,uint mod,uint key);
 [DllImport("user32.dll")]static extern bool UnregisterHotKey(IntPtr h,int id);
 static string root=AppDomain.CurrentDomain.BaseDirectory,folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),"ClipKey"),cfg=Path.Combine(root,"settings.txt");
 sealed class Caption{public string Text="";}
 Caption status=new Caption(),time=new Caption();
 Pick mode=new Pick(),key=new Pick(),screen=new Pick();
 Switch audio=new Switch(),microphone=new Switch(),hide=new Switch();

 NotifyIcon tray=new NotifyIcon();
 Timer timer=new Timer{Interval=300};
 Stopwatch clock=new Stopwatch();
 Process video;


 bool warned;
 bool finishing,closing,registered;
 string prefix,errors="";
 Icon idle,red;
 string[] keys;

 sealed class Pick{public int SelectedIndex;public string[] Items;public string Text{get{return Items[SelectedIndex];}}}
 sealed class Switch{
 bool value;
 public bool Enabled=true;
 public event EventHandler CheckedChanged;
 public bool Checked{get{return value;}set{if(this.value==value)return;this.value=value;if(CheckedChanged!=null)CheckedChanged(this,EventArgs.Empty);}}
 }
  [DllImport("user32.dll")]static extern bool ReleaseCapture();
 [DllImport("user32.dll")]static extern IntPtr SendMessage(IntPtr h,int msg,int w,int l);
 [DllImport("dwmapi.dll")]static extern int DwmSetWindowAttribute(IntPtr h,int id,ref int value,int bytes);
 readonly Switch startup=new Switch();
 const string runKey=@"Software\Microsoft\Windows\CurrentVersion\Run";
 const string runName="ClipKey";
 static string StartupCommand{get{return Quote(Application.ExecutablePath)+" --tray";}}
 bool syncStartup,exitRequested;
 bool startHidden=Environment.GetCommandLineArgs().Contains("--tray");
 [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int RegisterWindowMessage(string name);
 [DllImport("user32.dll")]static extern bool PostMessage(IntPtr hwnd,int message,IntPtr w,IntPtr l);
 static readonly int showMessage=RegisterWindowMessage("ClipKey.Recorder.Show.26AF2026");
 void ReadStartup(){
 syncStartup=true;
 try{
 using(var k=Registry.CurrentUser.OpenSubKey(runKey)){
 startup.Checked=k!=null&&String.Equals(k.GetValue(runName) as string,StartupCommand,StringComparison.OrdinalIgnoreCase);
 }
 startup.Enabled=true;
 }catch{startup.Enabled=false;}
 finally{syncStartup=false;}
 }
 void ChangeStartup(object sender,EventArgs args){
 if(syncStartup)return;
 try{
 using(var k=Registry.CurrentUser.CreateSubKey(runKey)){
 var old=k.GetValue(runName);
 if(old!=null&&!String.Equals(old as string,StartupCommand,StringComparison.OrdinalIgnoreCase))
 throw new InvalidOperationException("В автозагрузке уже есть другая запись ClipKey.");
 if(startup.Checked)k.SetValue(runName,StartupCommand,RegistryValueKind.String);
 else k.DeleteValue(runName,false);
 }
 }catch(Exception e){ReadStartup();MessageBox.Show(this,"Не удалось изменить автозагрузку. "+e.Message,"ClipKey");}
 }
 protected override void SetVisibleCore(bool value){
 if(startHidden&&value){
 startHidden=false;
 if(!IsHandleCreated)CreateHandle();
 base.SetVisibleCore(false);
 Bind();
 if(!registered)tray.ShowBalloonTip(3500,"ClipKey",status.Text,ToolTipIcon.Warning);
 return;
 }
 base.SetVisibleCore(value);
 }
 void ExitFromTray(){exitRequested=true;Close();}
 public Clip(){InitOptions();
 Font=new Font("Segoe UI",10);Text="ClipKey";idle=Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
 using(var b=new Bitmap(32,32)){using(Graphics g=Graphics.FromImage(b)){g.DrawIcon(idle,new Rectangle(0,0,32,32));g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;g.FillEllipse(Brushes.Crimson,14,14,18,18);g.FillRectangle(Brushes.White,19,19,8,8);}red=Icon.FromHandle(b.GetHicon());}

 BackColor=Color.FromArgb(21,22,23);FormBorderStyle=FormBorderStyle.FixedSingle;MaximizeBox=false;StartPosition=FormStartPosition.CenterScreen;
 using(var g=Graphics.FromHwnd(IntPtr.Zero)){float scale=Math.Min(g.DpiX/96f,Math.Min((Screen.PrimaryScreen.WorkingArea.Width-10)/694f,(Screen.PrimaryScreen.WorkingArea.Height-10)/510f));Size=new Size((int)Math.Round(694*scale),(int)Math.Round(510*scale));}MinimumSize=MaximumSize=Size;
 mode.Items=new[]{"Баланс","Игра","Компактный","Экономный","AV1 · CPU"};key.Items=keys;
 screen.Items=Screens().Select(ScreenLabel).ToArray();
 audio.Checked=hide.Checked=true;
  ReadStartup();startup.CheckedChanged+=ChangeStartup;Activated+=delegate{ReadStartup();};
 try{string[] p=File.ReadAllLines(cfg);key.SelectedIndex=int.Parse(p[0]);mode.SelectedIndex=int.Parse(p[1]);screen.SelectedIndex=int.Parse(p[2]);audio.Checked=p[3]=="1";hide.Checked=p[4]=="1";microphone.Checked=p.Length>5&&p[5]=="1";}catch{}
 audio.CheckedChanged+=AudioChanged;microphone.CheckedChanged+=AudioChanged;

 screen.SelectedIndex=Math.Max(0,Math.Min(screen.SelectedIndex,screen.Items.Length-1));mode.SelectedIndex=Math.Max(0,Math.Min(4,mode.SelectedIndex));key.SelectedIndex=Math.Max(0,Math.Min(keys.Length-1,key.SelectedIndex));
  tray.Icon=idle;tray.Text=Text;tray.Visible=true;
 var menu=new ContextMenuStrip();menu.Items.Add("Показать ClipKey",null,delegate{Reveal();});menu.Items.Add("Начать / остановить",null,delegate{Toggle();});menu.Items.Add("Мои записи",null,delegate{ShowLibrary();});menu.Items.Add("Выйти",null,delegate{ExitFromTray();});tray.ContextMenuStrip=menu;
 tray.DoubleClick+=delegate{Reveal();};tray.BalloonTipClicked+=delegate{ShowLibrary();};


 Shown+=delegate{Bind();StartWeb();};
 VisibleChanged+=delegate{if(Visible){StartWeb();Send(new{type="show"});if(pending=="settings")editing=true;}else{editing=false;Send(new{type="hide"});}};
 timer.Tick+=delegate{
 if(Visible&&WindowState!=FormWindowState.Minimized&&ready){Push();if(library&&Directory.GetLastWriteTimeUtc(folder)!=lastChange)LoadMovies();}
  if(video==null||finishing)return;
 DisplayTick();if(paused||changing)return;
 CheckFullscreen();
 if(!gotFrame&&clock.ElapsedMilliseconds-startedPart>6000){
 if(retries>0&&retries<3){Reconnect();return;}errors+="Окно не отдаёт кадры. Проверь, что игра не свёрнута."+Environment.NewLine;Finish();return;}
 if(gotFrame&&clock.ElapsedMilliseconds-startedPart>10000)retries=0;
 if(video.HasExited){
 if(gotFrame||retries>0||(On("window")&&!TargetAlive()))Reconnect();else Finish();
 return;
 }
 time.Text=clock.Elapsed.ToString(@"hh\:mm\:ss");
 tray.Text="● ClipKey  "+time.Text+"    "+key.Text+" — стоп";
 string warning=AudioWarning();if(warning!=""){status.Text="Запись · "+warning;if(!warned){tray.ShowBalloonTip(3000,"ClipKey",warning,ToolTipIcon.Warning);warned=true;}}
 };

 InitTools();MeterSetup();timer.Start();
  FormClosing+=delegate(object o,FormClosingEventArgs e){
 if(exporting&&exitRequested){exitRequested=false;e.Cancel=true;Reveal();Note("Дождись завершения экспорта");return;}
 if(e.CloseReason==CloseReason.UserClosing&&!exitRequested&&!closing){e.Cancel=true;Save();Hide();return;}
 if(video!=null||finishing){closing=true;e.Cancel=true;if(!finishing)Finish();}};

 VisibleChanged+=delegate{if(!Visible)StopPeek();};
 Resize+=delegate{if(WindowState==FormWindowState.Minimized)StopPeek();};
 FormClosed+=delegate{StopPeek();Save();for(int i=1;i<=5;i++)UnregisterHotKey(Handle,i);tray.Visible=false;tray.Dispose();};
 }
  void Save(){try{File.WriteAllLines(cfg,new[]{key.SelectedIndex.ToString(),mode.SelectedIndex.ToString(),screen.SelectedIndex.ToString(),audio.Checked?"1":"0",hide.Checked?"1":"0",microphone.Checked?"1":"0"});}catch{}}
 void Reveal(){Show();if(WindowState==FormWindowState.Minimized)ShowWindow(Handle,9);Activate();}
 class Movie{
 public string CacheKey{get{return path+"|"+size+"|"+date.Ticks;}}
 public string path,title,details;
 public long size;
 public DateTime date;
 static long Number(BinaryReader r,int n){
 long value=0;while(n-->0)value=checked(value*256+r.ReadByte());return value;
 }

 public double seconds;
 string Duration(string file){
 try{
 using(var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
 using(var r=new BinaryReader(stream)){
 long end=stream.Length;
 for(int i=0;i<256&&stream.Position+8<=end;i++){
 long start=stream.Position,len=Number(r,4),kind=Number(r,4);
 if(len==1)len=Number(r,8);
 if(len==0)len=end-start;
 if(len<stream.Position-start||len>end-start)break;
 if(kind==0x6d6f6f76){end=start+len;continue;} // moov
 if(kind==0x6d766864){ // mvhd
 int bytes=r.ReadByte()==1?8:4;stream.Position+=3+2*bytes;
 long scale=Number(r,4),ticks=Number(r,bytes);
 if(scale==0)break;
 seconds=(double)ticks/scale;var d=TimeSpan.FromSeconds(Math.Round(seconds));
 return d.ToString(d.TotalHours>=1?@"hh\:mm\:ss":@"mm\:ss");
 }
 stream.Position=start+len;
 }
 }
 }catch{}
 return "–:–";
 }
 public bool favorite;
 public Movie(FileInfo f){favorite=File.Exists(Path.ChangeExtension(f.FullName,"star"));
 path=f.FullName;date=f.LastWriteTime;size=f.Length;
 title=Path.GetFileNameWithoutExtension(path);
 details=date.ToString("dd.MM.yyyy   HH:mm")+"     ·     "+Duration(path)+"     ·     "+(size<1048576?(size/1024.0).ToString("0")+" КБ":(size/1048576.0).ToString("0.0")+" МБ");
 }
 }
 static Bitmap FirstFrame(string file){
 try{
 var start=new ProcessStartInfo(Path.Combine(root,"ffmpeg.exe"),
 "-nostdin -loglevel error -threads 2 -i "+Quote(file)+" -map 0:V:0 -frames:v 1 -vf scale=400:225:force_original_aspect_ratio=decrease,pad=400:225:(ow-iw)/2:(oh-ih)/2,setsar=1 -c:v png -threads 1 -f image2pipe pipe:1"){
 UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true};
 using(var p=Process.Start(start))
 using(var data=new MemoryStream()){
 var copy=p.StandardOutput.BaseStream.CopyToAsync(data);
 if(!p.WaitForExit(6000)){p.Kill();p.WaitForExit();}
 copy.GetAwaiter().GetResult();
 if(p.ExitCode!=0||data.Length==0)return null;
 data.Position=0;
 using(var source=Image.FromStream(data))return new Bitmap(source);
 }
 }catch{return null;}
 }
 void Folder(){Directory.CreateDirectory(folder);Process.Start("explorer.exe",Quote(folder));}
 void AudioChanged(object sender,EventArgs e){
 var toggle=(Switch)sender;
 bool mic=toggle==microphone;
 var track=mic?voice:desktop;
 if(video!=null&&!finishing&&!paused&&!changing){
 if(toggle.Checked)StartSound(track,mic);
 else{track.Pause();track.failed=false;}
 warned=false;
 status.Text="● Запись    "+key.Text+" — остановить";
 }
 Save();
 string msg=(mic?"Микрофон":"Системный звук")+(toggle.Checked?" включён":" выключен");
 if(video!=null&&track.failed)msg=AudioWarning();
 if(!Visible||WindowState==FormWindowState.Minimized||library)tray.ShowBalloonTip(1200,"ClipKey",msg,ToolTipIcon.Info);
 }

 void Bind(){
 for(int i=1;i<=5;i++)UnregisterHotKey(Handle,i);
 var bad=new System.Collections.Generic.List<string>();
 for(int i=0;i<5;i++){
 bool ok=Register(i+1,KeyIndex(i));if(!ok)bad.Add(Shortcut(i));
 if(i==0)registered=ok;

 }
 status.Text=bad.Count>0?"Занято: "+String.Join(", ",bad):key.Text+"   ·   "+(On("window")?Get("game"):"Готов к записи")+"   ·   "+Space();
 }
  [DllImport("user32.dll")]static extern bool ShowWindow(IntPtr h,int command);
 [DllImport("dwmapi.dll")]static extern int DwmExtendFrameIntoClientArea(IntPtr h,ref Margins margins);
 struct Margins{public int left,right,top,bottom;}
 protected override void OnHandleCreated(EventArgs e){
 base.OnHandleCreated(e);
 int dark=1,round=2;
 DwmSetWindowAttribute(Handle,20,ref dark,4);
 DwmSetWindowAttribute(Handle,33,ref round,4);
 var margins=new Margins{top=1};
 DwmExtendFrameIntoClientArea(Handle,ref margins);
 }
 protected override void WndProc(ref Message m){
 // DWM нужен штатный стиль окна. Заголовок рисует WebView2.
 if(showMessage!=0&&m.Msg==showMessage){Reveal();m.Result=IntPtr.Zero;return;}
 if(m.Msg==0x85){m.Result=IntPtr.Zero;return;}
 if(m.Msg==0x86){m.Result=new IntPtr(1);return;}
 if(m.Msg==0x83){m.Result=IntPtr.Zero;return;}
 if(m.Msg==0x312){
 int id=m.WParam.ToInt32();
 if(id==1)Toggle(true);else if(id==4)PauseVideo();else if(id==5)Mark();
 else if(!finishing&&(id==2||id==3)){var toggle=id==2?audio:microphone;toggle.Checked=!toggle.Checked;}
 return;
 }
 base.WndProc(ref m);
 }

 static string Quote(string s){return "\""+s+"\"";}
 const string AppId="ClipKey.ScreenRecorder";
 Windows.UI.Notifications.ToastNotifier notifier;
 Windows.UI.Notifications.ToastNotification startToast,endToast;
 void NotifyRecording(string title,string body,bool saved){
 try{
 ShowWindowsToast(title,body,saved);
 }catch{
 try{tray.ShowBalloonTip(3500,title,body,ToolTipIcon.Info);}catch{}
 }
 }
 void ShowWindowsToast(string title,string body,bool saved){
 if(notifier==null){
 using(var registration=Registry.CurrentUser.CreateSubKey(@"Software\Classes\AppUserModelId\"+AppId)){
 registration.SetValue("DisplayName","ClipKey");
 registration.SetValue("IconUri",Path.Combine(root,"ClipKey-Indigo.ico"));
 }
 notifier=Windows.UI.Notifications.ToastNotificationManager.CreateToastNotifier(AppId);
 }
 var xml=new Windows.Data.Xml.Dom.XmlDocument();
 xml.LoadXml("<toast duration='short'><visual><binding template='ToastGeneric'><text>"+System.Security.SecurityElement.Escape(title)+"</text><text>"+System.Security.SecurityElement.Escape(body)+"</text></binding></visual><audio silent='true'/></toast>");
 var toast=new Windows.UI.Notifications.ToastNotification(xml);
 if(saved)endToast=toast;else startToast=toast;
 toast.Activated+=delegate{
 try{BeginInvoke((Action)delegate{if(saved)ShowLibrary();else Reveal();});}catch(InvalidOperationException){}
 };
 notifier.Show(toast);
 }
 Process Run(string args,bool recording=false){
 bool announced=false;
 if(recording)args="-stats_period 0.15 -progress pipe:2 "+args;
 var p=new Process{StartInfo=new ProcessStartInfo(Path.Combine(root,"ffmpeg.exe"),"-hide_banner -loglevel error -nostats "+args){UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardError=true}};
 p.ErrorDataReceived+=delegate(object sender,DataReceivedEventArgs e){if(e.Data==null)return;
 if(recording&&e.Data.StartsWith("frame=")){
 int frames;
 if(!announced&&int.TryParse(e.Data.Substring(6),out frames)&&frames>0){
 announced=true;
 try{BeginInvoke((Action)delegate{
 if(video==p&&!finishing&&!p.HasExited){gotFrame=true;NotifyRecording(parts.Count==1?"Запись началась":"Запись продолжена",(On("window")?Get("game"):screen.Text)+(registered?"  ·  "+key.Text+" — остановить":""),false);}
 });}catch(InvalidOperationException){}
 }
 return;
 }
 if(recording&&(e.Data.StartsWith("bitrate=")||e.Data.StartsWith("speed=")||e.Data.Contains("=")&&!e.Data.Contains(" ")))return;
 if(errors.Length<3000)errors+=e.Data+Environment.NewLine;};p.Start();p.BeginErrorReadLine();return p;
 }
 class Track {
 public NAudio.CoreAudioApi.WasapiCapture capture;
 public Process encoder;
 public ProcessAudio processAudio;
 public volatile float peak;
 public WasapiOut silence;
 public volatile bool failed;
 public string file;
 public long offset;
 public string format;
 public Stopwatch clock;
 public int rate,align;
 long written;
 readonly object gate=new object();
 byte[] zeros=new byte[32768];
 System.Threading.Timer gap;
 bool muted,closed;
 public void Pause(){
 lock(gate){muted=true;}
 ReleaseDevice();
 lock(gate){
 if(encoder!=null&&gap==null)gap=new System.Threading.Timer(delegate{
 lock(gate){if(!closed&&muted)Fill();}
 },null,0,100);
 }
 }
 void Fill(){
 try{
 long remaining=(clock.ElapsedMilliseconds-offset)*rate/1000*align-written;
 while(remaining>0){
 int n=(int)Math.Min(remaining,zeros.Length);
 encoder.StandardInput.BaseStream.Write(zeros,0,n);written+=n;remaining-=n;
 }
 }catch{failed=true;}
 }
 public void Resume(){
 lock(gate){if(muted)Fill();muted=false;}
 }
 public void Write(byte[] data,int length){
 lock(gate){
 if(closed||muted)return;

 // Индикаторы показывают уровень до усиления.
 bool fp=format.Contains("f32");int stride=fp||format.Contains("s32")?4:format.Contains("s24")?3:2;
 double high=0;
 for(int k=0;k+stride<=length;k+=stride){
 double sample=fp?BitConverter.ToSingle(data,k):stride==4?BitConverter.ToInt32(data,k)/2147483648d:stride==3?((data[k]<<8)|(data[k+1]<<16)|(data[k+2]<<24))/2147483648d:BitConverter.ToInt16(data,k)/32768d;
 high=Math.Max(high,Math.Abs(sample));
 }
 peak=(float)Math.Min(100,Math.Round(high*100,3));
  try{encoder.StandardInput.BaseStream.Write(data,0,length);written+=length;}catch{failed=true;}
 }
 }
 void ReleaseDevice(){peak=0;if(processAudio!=null){processAudio.Dispose();processAudio=null;}
 if(capture!=null){try{capture.StopRecording();}catch{}try{capture.Dispose();}catch{}capture=null;}
 if(silence!=null){try{silence.Dispose();}catch{}silence=null;}
 }
 public void Stop(){
 ReleaseDevice();
 lock(gate){closed=true;if(gap!=null)gap.Dispose();if(muted&&encoder!=null)Fill();}
 if(encoder!=null){
 try{encoder.StandardInput.BaseStream.Close();}catch{}
 Wait(encoder);if(encoder.ExitCode!=0)failed=true;encoder.Dispose();
 }
 }
 public bool HasData(){return file!=null&&File.Exists(file)&&new FileInfo(file).Length>20;}
 }
 Track desktop,voice;
 string AudioWarning(){
 if(voice.failed&&desktop.failed)return "Микрофон и звук системы недоступны";
 if(voice.failed)return "Микрофон недоступен";
 if(desktop.failed)return "Звук системы недоступен";
 return "";
 }
 void StartSound(Track track,bool microphone){
 try{
 bool scoped=!microphone&&AudioSource!=0;
 if(scoped)track.processAudio=new ProcessAudio(track,AudioSource==1?gamePid:Discord(),AudioSource==2);
 else track.capture=microphone?new NAudio.CoreAudioApi.WasapiCapture():new WasapiLoopbackCapture();
 var fmt=scoped?new WaveFormat(48000,16,2):track.capture.WaveFormat;
 string pcm=fmt.BitsPerSample==32?(fmt.Encoding==WaveFormatEncoding.Pcm?"s32le":"f32le"):fmt.BitsPerSample==24?"s24le":"s16le";
 track.file=prefix+(microphone?".mic.aac":".aac");
 string input="-f "+pcm+" -ar "+fmt.SampleRate+" -ac "+fmt.Channels;
 if(track.encoder==null){
 track.clock=clock;track.rate=fmt.SampleRate;track.align=fmt.BlockAlign;track.format=input;
 track.offset=clock.ElapsedMilliseconds;
 File.WriteAllLines(prefix+".sync",new[]{desktop.offset.ToString(),voice.offset.ToString()});
 string filter=(microphone&&On("noise")?"afftdn=nf=-28,":"")+"volume="+Dec(Num(microphone?"micGain":"systemGain",100)/100d);
 track.encoder=Run(input+" -i pipe:0 -af "+filter+" -ar 48000 "+(microphone?"-ac 1 -c:a aac -b:a 96k":"-ac 2 -c:a aac -b:a 128k")+" -f adts "+Quote(track.file));
 }else if(track.format!=input)throw new InvalidOperationException();
 track.failed=false;
 if(scoped){track.Resume();track.processAudio.Start();return;}
 track.capture.DataAvailable+=delegate(object o,WaveInEventArgs e){track.Write(e.Buffer,e.BytesRecorded);};
 track.capture.RecordingStopped+=delegate(object o,StoppedEventArgs e){if(e.Exception!=null)track.failed=true;};
 if(!microphone){track.silence=new WasapiOut();track.silence.Init(new SilenceProvider(fmt));track.silence.Play();}
 track.Resume();track.capture.StartRecording();
 }catch{track.failed=true;track.Pause();}
 }

 void Lock(bool on){tray.Icon=on?red:idle;Push();}
 bool galleryRequested;
 void Toggle(bool hotkey=false){if(selecting)return;StopPeek();editing=false;ShowRecorder(false);
  if(finishing||editing)return;if(video!=null){galleryRequested|=hotkey;Finish();return;}
 try{
 Directory.CreateDirectory(folder);Save();errors="";warned=false;desktop=new Track();voice=new Track();
 prefix=Path.Combine(folder,"ClipKey "+DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss-fff"));
 int m=mode.SelectedIndex,fps=FrameRate(m);
 string codec=m==2?"hevc_nvenc":"h264_nvenc";
 int max=RateLimit(m);
 string src=CaptureSource(fps,m);
  string args="-filter_complex "+Quote(src+"[v]")+" -map [v] -an -c:v "+codec+" -preset p5 -tune hq -rc vbr -cq "+(m==2?27:m==1?22:23)+" -b:v 0 -maxrate "+max+"M -bufsize "+(2*max)+"M -g "+(fps*2)+" -fps_mode cfr -cluster_time_limit 1000 "+Quote(prefix+".mkv");
 if(m==4)args="-filter_complex "+Quote(src+"[v]")+" -map [v] -an -c:v libaom-av1 -usage realtime -cpu-used 8 -row-mt 1 -threads 8 -lag-in-frames 0 -b:v 3M -g 60 -fps_mode cfr -cluster_time_limit 1000 "+Quote(prefix+".mkv");
 if(hide.Checked&&registered)Hide();else if(!registered)Reveal();
 sourceArgs=args.Substring(0,args.Length-Quote(prefix+".mkv").Length);clock.Restart();video=StartPart();Lock(true);StartHud();extraMessage="";
 if(audio.Checked)StartSound(desktop,false);if(microphone.Checked)StartSound(voice,true);
 status.Text="● Запись   ·   "+key.Text+" — стоп";time.Text="00:00:00";
 }catch(Exception e){EndVisuals();Reveal();MessageBox.Show(e.Message);if(video!=null)Finish();}
 }
 static void Wait(Process p){if(p==null)return;if(!p.WaitForExit(5000)){p.Kill();p.WaitForExit();}else p.WaitForExit();}
 async void Finish(){
 if(finishing||video==null)return;
 if(changing){stopRequested=true;return;}EndVisuals();
 bool showSaved=galleryRequested,saved=false;galleryRequested=false;
 finishing=true;audio.Enabled=microphone.Enabled=false;clock.Stop();status.Text="Сохранение…";bool failed=(video.HasExited||!gotFrame)&&!paused;
 string path=prefix+".mp4",v=prefix+".mkv";bool want=audio.Checked,wantMic=microphone.Checked,hevc=mode.SelectedIndex==2;
 try{
 try{if(!video.HasExited&&!paused)video.StandardInput.WriteLine("q");}catch{}
 await Task.Run(delegate{
 desktop.Stop();voice.Stop();
 Wait(video);failed|=parts.Any(file=>!File.Exists(file)||new FileInfo(file).Length<=1000);v=JoinParts(parts.ToArray(),prefix);
 if(!File.Exists(v)||new FileInfo(v).Length<1000)throw new Exception("Нет кадров. Проверь выбранный экран и доступность NVENC.");
 if(want&&!desktop.HasData())desktop.failed=true;if(wantMic&&!voice.HasData())voice.failed=true;
 string muxPath=prefix+".mp4.partial";Clean(muxPath);
 using(var mux=Run(Mix(v,muxPath,hevc,desktop,voice,On("tracks")))){
 mux.WaitForExit();if(mux.ExitCode!=0)throw new Exception("Ошибка упаковки MP4. Исходная запись оставлена в папке.");}
 File.Move(muxPath,path);Clean(v);foreach(string part in parts)Clean(part);Clean(desktop.file);Clean(voice.file);Clean(prefix+".sync");Clean(prefix+".txt");
 if(Num("split")>0||On("compress"))PostProcess(path,clock.Elapsed.TotalSeconds);
 });
 status.Text=(failed?"Запись прервалась. ":"")+"Сохранено  ·  "+(new FileInfo(path).Length/1048576.0).ToString("0.0")+" МБ"+(AudioWarning()!=""?"  ·  "+AudioWarning():"");
 saved=true;
 status.Text+=extraMessage;
 NotifyRecording(failed?"Запись прервалась":"Запись завершена",status.Text+"  ·  "+clock.Elapsed.ToString(@"hh\:mm\:ss"),true);
 }catch(Exception e){NotifyRecording("Ошибка записи","Не удалось сохранить видео. Открой ClipKey для подробностей.",false);status.Text="Не удалось записать";Reveal();MessageBox.Show(this,e.Message+"\n"+errors,"ClipKey");}
 finally{video.Dispose();video=null;paused=false;finishing=false;audio.Enabled=microphone.Enabled=true;Lock(false);
 if(showSaved&&saved&&!closing){revision++;pendingMovie=Path.GetFileName(path);ShowLibrary();}
 else if(library)LoadMovies();
 tray.Text=Text;if(closing)BeginInvoke((Action)Close);}
 }
 [STAThread]static void Main(){SetProcessDPIAware();Application.EnableVisualStyles();bool first;using(var gate=new System.Threading.Mutex(true,@"Local\ClipKey.Recorder.v1",out first)){if(!first){if(showMessage!=0&&!Environment.GetCommandLineArgs().Contains("--tray"))PostMessage(new IntPtr(0xffff),showMessage,IntPtr.Zero,IntPtr.Zero);return;}Application.Run(new Clip());}}
}
