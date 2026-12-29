using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Windows.Forms;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
public partial class Clip {
 const string origin="https://clipkey.local/";
 WebView2 web;
 bool ready,library,exporting;
 int revision;
 string pendingMovie;
 DateTime lastChange;
 string pending="home",lastState="",pendingFolder;
 JavaScriptSerializer json=new JavaScriptSerializer{MaxJsonLength=16000000};
 Dictionary<string,Movie> items=new Dictionary<string,Movie>();
 Dictionary<string,string> thumbs=new Dictionary<string,string>();
 System.Threading.SemaphoreSlim thumbSlots=new System.Threading.SemaphoreSlim(2);
 Rectangle playerRestoreBounds;
 void PlayerFullscreen(bool active){
 if(IsDisposed||active==!playerRestoreBounds.IsEmpty)return;
 int corners=active?1:2;
 if(active){
 playerRestoreBounds=Bounds;
 var monitor=Screen.FromHandle(Handle).Bounds;
 MaximumSize=Size.Empty;MinimumSize=Size.Empty;
 FormBorderStyle=FormBorderStyle.None;
 Bounds=monitor;
 }else{
 FormBorderStyle=FormBorderStyle.FixedSingle;
 Bounds=playerRestoreBounds;
 MinimumSize=MaximumSize=playerRestoreBounds.Size;
 playerRestoreBounds=Rectangle.Empty;
 }
 DwmSetWindowAttribute(Handle,33,ref corners,4);
 }
 async void StartWeb(){
 if(web!=null||IsDisposed)return;
 try{
 web=new WebView2{Dock=DockStyle.Fill,DefaultBackgroundColor=BackColor,AllowExternalDrop=false};
 Controls.Add(web);
 var env=await CoreWebView2Environment.CreateAsync(null,Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"ClipKey","Browser"));
 await web.EnsureCoreWebView2Async(env);
 using(var g=CreateGraphics())web.ZoomFactor=ClientSize.Width/(694.0*g.DpiX/96.0);
 var core=web.CoreWebView2;
 core.ContainsFullScreenElementChanged+=delegate{PlayerFullscreen(core.ContainsFullScreenElement);};
 var st=core.Settings;
 st.AreDefaultContextMenusEnabled=false;st.AreDevToolsEnabled=false;st.IsStatusBarEnabled=false;st.IsZoomControlEnabled=false;st.AreBrowserAcceleratorKeysEnabled=false;st.AreHostObjectsAllowed=false;
 st.IsNonClientRegionSupportEnabled=true;
 core.NavigationStarting+=(o,e)=>{if(e.Uri!=origin)e.Cancel=true;};
 core.NewWindowRequested+=(o,e)=>e.Handled=true;
 core.PermissionRequested+=(o,e)=>e.State=CoreWebView2PermissionState.Deny;
 core.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All);
 core.WebResourceRequested+=Resource;
 core.WebMessageReceived+=(o,e)=>{
 if(e.Source!=origin)return;
 var body=e.WebMessageAsJson;
 BeginInvoke((Action)delegate{Dispatch(body);});
 };
 core.Navigate(origin);
 }catch(Exception e){if(!IsDisposed)MessageBox.Show(this,e.Message,"ClipKey · WebView2");}
 }
 void Resource(object sender,CoreWebView2WebResourceRequestedEventArgs e){
 var env=web.CoreWebView2.Environment;
 try{
 string uri=e.Request.Uri;
 if(uri==origin+"brand.png"||uri==origin+"favicon.ico"){
 e.Response=env.CreateWebResourceResponse(typeof(Clip).Assembly.GetManifestResourceStream("brand.png"),200,"OK","Content-Type: image/png\r\nCache-Control: no-store");return;
 }
 if(uri==origin){
 e.Response=env.CreateWebResourceResponse(typeof(Clip).Assembly.GetManifestResourceStream("index.html"),200,"OK","Content-Type: text/html; charset=utf-8\r\nCache-Control: no-store");return;
 }
 if(uri.StartsWith(origin+"media/")){
 string id=Uri.UnescapeDataString(uri.Substring((origin+"media/").Length));
 Movie m;
 if(items.TryGetValue(id,out m)){
 var file=new FileStream(m.path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
 string range=e.Request.Headers.Contains("Range")?e.Request.Headers.GetHeader("Range"):"";
 long pos=0;
 bool part=range.StartsWith("bytes=")&&long.TryParse(range.Substring(6).Split('-')[0],out pos);
 if(pos>=file.Length||pos<0){file.Dispose();e.Response=env.CreateWebResourceResponse(null,416,"Range Not Satisfiable","");return;}
 file.Position=pos;
 var headers="Content-Type: video/mp4\r\nAccept-Ranges: bytes\r\nCache-Control: no-store\r\nContent-Length: "+(file.Length-pos);
 if(part)headers+="\r\nContent-Range: bytes "+pos+"-"+(file.Length-1)+"/"+file.Length;
 e.Response=env.CreateWebResourceResponse(file,part?206:200,part?"Partial Content":"OK",headers);return;
 }
 }
 }catch{}
 e.Response=env.CreateWebResourceResponse(null,404,"Not Found","");
 }
 void Send(object message){
 if(!ready||IsDisposed||web.IsDisposed)return;
 web.CoreWebView2.PostWebMessageAsJson(json.Serialize(message));
 }
 void Note(string text){Send(new{type="note",text});}
 static int RateLimit(int index){return new[]{8,14,5,4,3}[index];}
 static int FrameRate(int index){return index==1?60:30;}
 static Screen[] Screens(){return Screen.AllScreens.OrderByDescending(x=>x.Primary).ToArray();}
 static string ScreenLabel(Screen scr,int index){return (scr.Primary?"Основной":"Экран "+(index+1))+" · "+scr.Bounds.Width+" × "+scr.Bounds.Height;}
 string OutputSize(Rectangle b){
 if(On("window"))return mode.SelectedIndex>=3?"По ширине · 720p":"По размеру окна";
 if(!region.IsEmpty)b=region;
 if(mode.SelectedIndex>=3)return (Math.Round(360d*b.Width/b.Height)*2)+" × 720";
 return b.Width+" × "+b.Height;
 }
 double? CurrentSize(){
 if(video==null||finishing)return null;
 try{long bytes=0;foreach(string part in parts){var f=new FileInfo(part);if(f.Exists)bytes+=f.Length;}
 return bytes/1048576d;}catch(IOException){return null;}
 }
 Process peekProcess;
 int peekVersion;
 void StopPeek(){
 peekVersion++;
 var p=peekProcess;peekProcess=null;
 if(p!=null)try{if(!p.HasExited)p.Kill();}catch{}
 }
 async void WindowPreview(){
 if(peekProcess!=null)return;
 IntPtr h;
 if(FindGame(out h)==0||IsIconic(h)){Send(new{type="peekError"});return;}
 int version=peekVersion;
 using(var p=new Process()){
 try{
 p.StartInfo=new ProcessStartInfo(Path.Combine(root,"ffmpeg.exe"),"-nostdin -loglevel error -filter_complex_threads 1 -filter_complex gfxcapture=hwnd="+h.ToInt64()+":capture_cursor=1:width=-2:height=-2:max_framerate=4:resize_mode=scale_aspect,hwdownload,format=bgra,scale=700:250:force_original_aspect_ratio=decrease -an -threads 1 -fps_mode passthrough -c:v mjpeg -q:v 4 -flush_packets 1 -f image2pipe pipe:1"){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
 p.Start();peekProcess=p;p.BeginErrorReadLine();
 await Task.Run(delegate{
 using(var input=new BufferedStream(p.StandardOutput.BaseStream,65536))
 using(var frame=new MemoryStream()){
 int prev=-1,b;
 while((b=input.ReadByte())>=0){
 frame.WriteByte((byte)b);
 if(frame.Length>2000000)break;
 if(prev==255&&b==217){
 string data=Convert.ToBase64String(frame.ToArray());frame.SetLength(0);
 Invoke((Action)delegate{if(version==peekVersion)Send(new{type="peek",data});});
 }
 prev=b;
 }
 }
 });
 }catch{}
 finally{if(version==peekVersion){StopPeek();Send(new{type="peekError"});}}
 }
 }
 bool peeking;
 async void Peek(){
 if(peeking||video!=null||pending!="home"||!Visible||WindowState==FormWindowState.Minimized)return;
 if(On("window")){WindowPreview();return;}
 int version=peekVersion;peeking=true;
 try{
 int index=screen.SelectedIndex;var bounds=Screens()[index].Bounds;
 if(!region.IsEmpty){if(regionScreen!=bounds)throw new Exception();bounds=new Rectangle(bounds.X+region.X,bounds.Y+region.Y,region.Width,region.Height);}
 var data=await Task.Run(delegate{
 using(var src=new Bitmap(bounds.Width,bounds.Height))
 using(var g=Graphics.FromImage(src)){
 g.CopyFromScreen(bounds.Location,Point.Empty,bounds.Size);
 double scale=Math.Min(700d/src.Width,250d/src.Height);
 using(var small=new Bitmap(src,Math.Max(1,(int)(src.Width*scale)),Math.Max(1,(int)(src.Height*scale))))
 using(var ms=new MemoryStream()){small.Save(ms,System.Drawing.Imaging.ImageFormat.Jpeg);return Convert.ToBase64String(ms.ToArray());}
 }
 });
 if(version==peekVersion&&index==screen.SelectedIndex&&video==null&&Visible)Send(new{type="peek",data});
 }catch{Send(new{type="peekError"});}
 finally{peeking=false;}
 }
 NAudio.CoreAudioApi.MMDevice outputDevice;
 DateTime retryDevice;
 double IdleLevel(){
 if(!On("meters")||!audio.Checked||AudioSource!=0||DateTime.UtcNow<retryDevice)return -1;
 try{
 if(outputDevice==null)using(var devices=new NAudio.CoreAudioApi.MMDeviceEnumerator())outputDevice=devices.GetDefaultAudioEndpoint(NAudio.CoreAudioApi.DataFlow.Render,NAudio.CoreAudioApi.Role.Multimedia);
 return Math.Round(outputDevice.AudioMeterInformation.MasterPeakValue*100,2);
 }catch{outputDevice=null;retryDevice=DateTime.UtcNow.AddSeconds(5);return -1;}
 }
 void MeterSetup(){
 var meterTimer=new Timer{Interval=100};
 double oldSys=-5,oldMic=-5;
 meterTimer.Tick+=delegate{
 if(!ready||!Visible||WindowState==FormWindowState.Minimized||pending!="home")return;
 var sys=video==null?IdleLevel():desktop.peak;
 var mic=video==null?-1:voice.peak;
 if(sys==oldSys&&mic==oldMic)return;
 oldSys=sys;oldMic=mic;Send(new{type="levels",sys,mic});
 };
 meterTimer.Start();FormClosed+=delegate{meterTimer.Dispose();if(outputDevice!=null)outputDevice.Dispose();};
 }
 void Push(){
 if(!ready||IsDisposed||web.IsDisposed)return;
 var detected=Screens();
 if(detected.Length==0)return;
 if(video==null){screen.Items=detected.Select(ScreenLabel).ToArray();screen.SelectedIndex=Math.Min(screen.SelectedIndex,detected.Length-1);}
 int selected=Math.Min(screen.SelectedIndex,detected.Length-1);
 string data=json.Serialize(new{type="state",monitors=detected.Select(b=>new{x=b.Bounds.X,y=b.Bounds.Y,w=b.Bounds.Width,h=b.Bounds.Height,primary=b.Primary}).ToArray(),
 resolution=OutputSize(detected[selected].Bounds),maxRate=RateLimit(mode.SelectedIndex),fps=FrameRate(mode.SelectedIndex),mini=On("mini"),hasProfile=opt.ContainsKey(ProfileKey),area=region.IsEmpty?"":region.Width+" × "+region.Height+" · "+region.X+", "+region.Y,codec=mode.SelectedIndex==4?"AV1":mode.SelectedIndex==2?"HEVC (H.265)":"H.264",mb=CurrentSize(),record=video!=null,busy=finishing,changing,paused,seconds=(int)clock.Elapsed.TotalSeconds,
 system=audio.Checked,mic=microphone.Checked,hide=hide.Checked,startup=startup.Checked,startupOK=startup.Enabled,
 mode=mode.SelectedIndex,display=selected,screens=screen.Items,keys=Enumerable.Range(0,5).Select(Shortcut).ToArray(),
 message=status.Text,limit=Num("limit",25),autoCompress=On("compress"),handle=chosen==null?0:chosen.handle,caption=chosen==null?"":chosen.title,game=Get("game"),window=On("window"),space=Space(),source=AudioSource,meter=On("meters"),
 sysLevel=video==null?IdleLevel():desktop.peak,micLevel=video==null?-1:voice.peak});
 if(data==lastState)return;lastState=data;web.CoreWebView2.PostWebMessageAsJson(data);
 }
 void ShowLibrary(){Reveal();pending="gallery";Send(new{type="go",value=pending});}
 void ShowRecorder(bool animated=true){if(editing)return;pending="home";library=false;Send(new{type="go",value=pending});}
 async void LoadMovies(){
 if(!ready)return;
 int rev=++revision;string path=folder;
 try{
 Directory.CreateDirectory(path);lastChange=Directory.GetLastWriteTimeUtc(path);
 var result=await Task.Run(()=>new DirectoryInfo(path).EnumerateFiles("*.mp4").Where(f=>f.Extension.Equals(".mp4",StringComparison.OrdinalIgnoreCase)&&f.Length>0).OrderByDescending(f=>f.LastWriteTimeUtc).Select(f=>new Movie(f)).ToArray());
 if(rev!=revision||IsDisposed)return;
 items=result.ToDictionary(m=>Path.GetFileName(m.path));
 string focus=pending=="gallery"?pendingMovie:null;
 Send(new{type="list",focus=focus,list=items.Select(pair=>new{id=pair.Key,name=pair.Value.title,size=pair.Value.size,date=pair.Value.date.ToString("dd.MM.yyyy · HH:mm"),seconds=pair.Value.seconds,star=pair.Value.favorite}).ToArray()});
 if(focus!=null)pendingMovie=null;
 }catch(Exception e){Note(e.Message);}
 }
 async void Thumbnail(string id,Movie m){
 string cache=m.CacheKey,data;
 if(!thumbs.TryGetValue(cache,out data)){
 await thumbSlots.WaitAsync();
 try{
 if(!library||!items.ContainsKey(id)||IsDisposed)return;
 data=await Task.Run(delegate{
 using(var b=FirstFrame(m.path))using(var ms=new MemoryStream()){
 if(b==null)return "";
 b.Save(ms,System.Drawing.Imaging.ImageFormat.Jpeg);
 return Convert.ToBase64String(ms.ToArray());
 }});
 if(thumbs.Count>=65)thumbs.Remove(thumbs.Keys.First());
 thumbs[cache]=data;
 }finally{thumbSlots.Release();}
 }
 Send(new{type="thumb",id,data});
 }
 void Options(){
 pendingFolder=folder;
 Send(new{type="options",values=opt,folder,combos,commands,games=Games().Skip(1).ToArray(),indices=Enumerable.Range(0,5).Select(KeyIndex).ToArray()});
 }
 int AudioSource {get{return On("window")?Num("appSource",Num("source")==1?1:0):Num("source");}}
 void Apply(Dictionary<string,object> msg){
 if(video!=null)return;
 var v=(Dictionary<string,object>)msg["values"];
 var newOpt=new Dictionary<string,string>(opt);
 foreach(string flag in "window auto hud pointer fullscreenFix stamp inputs noise tracks meters compress".Split(' '))newOpt[flag]=Convert.ToBoolean(v[flag])?"1":"0";
 foreach(string name in "systemGain micGain split limit source".Split(' ')){
 int value=Convert.ToInt32(v[name]);
 if(value<0||value>(name=="source"?2:name=="limit"?4096:200)||(name=="limit"&&value==0))throw new Exception("Проверь параметры");
 newOpt[name]=value.ToString();
 }
 int appSource=Convert.ToInt32(v["appSource"]);
 if(appSource<0||appSource>1)return;
 newOpt["appSource"]=appSource.ToString();
 string game=(string)v["game"];
 if(game.IndexOfAny(Path.GetInvalidFileNameChars())>=0)throw new Exception("Недопустимое имя приложения");
 if(game==""&&(newOpt["window"]=="1"||newOpt["inputs"]=="1"||newOpt["auto"]=="1"||(newOpt["window"]=="0"&&newOpt["source"]=="1")))throw new Exception("Сначала выбери игру на вкладке записи");
 if(newOpt["auto"]=="1"&&newOpt["window"]=="0"&&(!On("auto")||On("window"))&&MessageBox.Show(this,"При запуске игры будет записываться весь монитор. Продолжить?","ClipKey",MessageBoxButtons.YesNo)!=DialogResult.Yes)return;
 var indices=((System.Collections.IEnumerable)msg["indices"]).Cast<object>().Select(x=>Convert.ToInt32(x)).ToArray();
 if(indices.Length!=5||indices.Distinct().Count()!=5||indices.Any(i=>i<0||i>=combos.Length))throw new Exception("Выбери пять разных сочетаний");
 for(int i=1;i<5;i++)newOpt["hot"+i]=indices[i].ToString();
 Directory.CreateDirectory(pendingFolder);newOpt["folder"]=pendingFolder;newOpt["game"]=game;
 bool switchProfile=newOpt["window"]=="1"&&(!On("window")||game!=Get("game"));
 if(game!=Get("game"))chosen=null;opt=newOpt;if(On("window"))region=Rectangle.Empty;if(switchProfile)LoadProfile();folder=pendingFolder;key.SelectedIndex=indices[0];Persist();Save();Bind();seenPid=0;editing=false;ShowRecorder();Note("Настройки сохранены");
 }
 async void Dispatch(string body){
 try{
 var msg=json.Deserialize<Dictionary<string,object>>(body);string cmd=(string)msg["cmd"];
 string id=msg.ContainsKey("id")?(string)msg["id"]:"";Movie m;
 if(cmd=="drag"){
 try{
 if((Control.MouseButtons&MouseButtons.Left)!=0&&items.TryGetValue(id,out m)&&File.Exists(m.path)){
 var drop=new DataObject();drop.SetData(DataFormats.FileDrop,true,new[]{m.path});
 web.DoDragDrop(drop,DragDropEffects.Copy);
 }
 }finally{Send(new{type="dragEnd"});}
 return;
 }
 switch(cmd){
 case "ready":ready=true;lastState="";Push();Send(new{type="go",value=pending});break;
  case "windows":
 choices=await Task.Run(()=>WindowsList());
 Send(new{type="windows",apps=choices});return;
 case "chooseWindow":{
 if(video!=null||finishing)return;
 var app=choices.FirstOrDefault(x=>x.handle==Convert.ToInt64(msg["handle"]));
 if(app==null||!app.Alive()){Note("Окно уже закрыто");return;}
 StopPeek();region=Rectangle.Empty;chosen=app;opt["game"]=app.name;opt["window"]="1";LoadProfile();Persist();seenPid=app.pid;break;}
 case "area":PickArea();break;
 case "mini":if(video==null){opt["mini"]=On("mini")?"0":"1";Persist();}break;
 case "saveProfile":case "loadProfile":case "deleteProfile":
 if(video==null&&On("window")){
 if(cmd=="saveProfile")SaveProfile();
 else if(cmd=="loadProfile"){LoadProfile();Persist();}
 else{opt.Remove(ProfileKey);Persist();Note("Профиль удалён");}
 }break;
 case "stopPeek":StopPeek();return;
 case "peek":Peek();return;
 case "min":editing=false;WindowState=FormWindowState.Minimized;break;
 case "close":Close();break;
 case "page":
 pending=(string)msg["page"];library=pending=="gallery"||pending=="player";editing=pending=="settings";
 if(pending=="gallery")LoadMovies();if(editing)Options();break;
 case "record":Toggle();break;
 case "pause":PauseVideo();break;
 case "mark":Mark();Note(status.Text);break;
 case "appOnly":
 if(video==null&&!finishing&&On("window")){opt["appSource"]=AudioSource==1?"0":"1";Persist();}
 break;
 case "system":if(!finishing)audio.Checked=!audio.Checked;break;
 case "mic":if(!finishing)microphone.Checked=!microphone.Checked;break;
 case "startup":startup.Checked=!startup.Checked;break;
 case "hide":hide.Checked=!hide.Checked;Save();break;
 case "mode":case "display":
 if(video==null){var c=cmd=="mode"?mode:screen;int index=Convert.ToInt32(msg["index"]);if(index>=0&&index<c.Items.Length){if(cmd=="display"&&On("window")){
 if(On("auto")&&MessageBox.Show(this,"При запуске игры будет записываться весь монитор. Продолжить?","ClipKey",MessageBoxButtons.YesNo)!=DialogResult.Yes)return;
 StopPeek();opt["window"]="0";Persist();}
 if(cmd=="display"){StopPeek();region=Rectangle.Empty;}
 c.SelectedIndex=index;Save();}}break;
 case "folder":Folder();break;
 case "selectFolder":using(var d=new FolderBrowserDialog{SelectedPath=pendingFolder})if(d.ShowDialog(this)==DialogResult.OK){pendingFolder=d.SelectedPath;Send(new{type="folder",value=pendingFolder});}break;
 case "selectGame":using(var d=new OpenFileDialog{Filter="Приложения|*.exe"})if(d.ShowDialog(this)==DialogResult.OK)Send(new{type="game",value=Path.GetFileNameWithoutExtension(d.FileName)});break;
 case "apply":Apply(msg);break;
 case "recover":Recover(this);break;
 default:
 if(!items.TryGetValue(id,out m)||!File.Exists(m.path))return;
 string path=m.path;
 switch(cmd){
 case "preview":Thumbnail(id,m);break;
 case "play":
 var lines=File.Exists(Side(path,"marks"))?File.ReadAllLines(Side(path,"marks")):new string[0];
 Send(new{type="play",id,marks=lines.Select(x=>{long p;return long.TryParse(x,out p)?p/1000d:0;}).ToArray()});break;
 case "open":Process.Start(new ProcessStartInfo(path){UseShellExecute=true});break;
 case "locate":Process.Start("explorer.exe","/select,"+Quote(path));break;
 case "star":if(Star(m))File.Delete(Side(path,"star"));else File.WriteAllText(Side(path,"star"),"★");LoadMovies();break;

 case "path":Clipboard.SetText(path);Note("Путь скопирован");break;
 case "copy":var collection=new System.Collections.Specialized.StringCollection();collection.Add(path);Clipboard.SetFileDropList(collection);Note("Видео скопировано");break;
 case "rename":
 var name=((string)msg["name"]).Trim();
 if(name.Length==0||name.IndexOfAny(Path.GetInvalidFileNameChars())>=0||name.EndsWith("."))throw new Exception("Проверь имя файла");
 string dest=Path.Combine(folder,name+".mp4");if(name==m.title)return;
 File.Move(path,dest);foreach(var ext in new[]{"marks","star"})if(File.Exists(Side(path,ext))&&!File.Exists(Side(dest,ext)))File.Move(Side(path,ext),Side(dest,ext));
 LoadMovies();break;
 case "delete":
 if(MessageBox.Show(this,"Переместить «"+m.title+"» в корзину?","ClipKey",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
 foreach(var file in new[]{path,Side(path,"star"),Side(path,"marks")})if(File.Exists(file))Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(file,Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
 LoadMovies();break;
 case "export":
 if(exporting)return;
 double from=Convert.ToDouble(msg["lo"]),to=Convert.ToDouble(msg["hi"]);int limit=Convert.ToInt32(msg["limit"]);
 if(from<0||to-from<.15||limit<0||limit>4096)throw new Exception("Проверь границы фрагмента и размер");
 exporting=true;Send(new{type="export",busy=true});
 try{await Task.Run(()=>Export(path,from,to,limit));Note("Копия сохранена в галерее");LoadMovies();}
 finally{exporting=false;Send(new{type="export",busy=false});}break;
 }break;
 }
 Push();
 }catch(Exception e){Note(e.Message);}
 }
}
