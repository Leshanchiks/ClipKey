using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Threading.Tasks;
using System.Collections.Generic;
partial class Clip {
 [DllImport("user32.dll")]static extern bool SetWindowDisplayAffinity(IntPtr h,uint mode);
 [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
 [DllImport("user32.dll")]static extern short GetAsyncKeyState(int key);
 [DllImport("user32.dll")]static extern bool IsWindow(IntPtr h);
 [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr h,out int pid);
 IntPtr targetWindow;
 int gamePid,seenPid;
 string sourceArgs;
 bool paused,automatic;
 List<string> parts=new List<string>();
 Form hud;
 Timer inputTimer;
 string overlayText="";
 static int OwnPid=Process.GetCurrentProcess().Id;
 string[] Games(){
 var names=new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
 if(Get("game")!="")names.Add(Get("game"));
 foreach(var p in Process.GetProcesses())using(p)try{if(p.Id!=OwnPid&&p.MainWindowHandle!=IntPtr.Zero)names.Add(p.ProcessName);}catch{}
 return new[]{"Выбери запущенное приложение"}.Concat(names).ToArray();
 }
 delegate bool WindowVisitor(IntPtr h,IntPtr data);
 [DllImport("user32.dll")]static extern bool EnumWindows(WindowVisitor visitor,IntPtr data);
 [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr h);
 [DllImport("user32.dll")]static extern bool IsIconic(IntPtr h);
 [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetWindowText(IntPtr h,System.Text.StringBuilder text,int max);
 [DllImport("user32.dll")]static extern int GetWindowLong(IntPtr h,int index);
 [DllImport("dwmapi.dll")]static extern int DwmGetWindowAttribute(IntPtr h,int attr,out int value,int size);
 class AppChoice {
 public long handle;
 public int pid;
 public string name,title,image;
 public bool Alive(){int current;return GetWindowThreadProcessId(new IntPtr(handle),out current)!=0&&current==pid;}
 }
 AppChoice chosen;
 List<AppChoice> choices=new List<AppChoice>();
 static string AppIcon(Process p){
 Icon app=null;
 try{app=Icon.ExtractAssociatedIcon(p.MainModule.FileName);}catch{}
 using(app)
 using(var bitmap=(app??SystemIcons.Application).ToBitmap())
 using(var stream=new MemoryStream()){
 bitmap.Save(stream,System.Drawing.Imaging.ImageFormat.Png);
 return Convert.ToBase64String(stream.ToArray());
 }
 }
 static List<AppChoice> WindowsList(){
 var result=new List<AppChoice>();
 EnumWindows(delegate(IntPtr h,IntPtr unused){
 try{
 int pid,hidden;
 if(!IsWindowVisible(h)||(GetWindowLong(h,-20)&0x80)!=0||GetWindowThreadProcessId(h,out pid)==0||pid==OwnPid)return true;
 var text=new System.Text.StringBuilder(300);
 if(GetWindowText(h,text,300)==0||DwmGetWindowAttribute(h,14,out hidden,4)==0&&hidden!=0)return true;
 using(var p=Process.GetProcessById(pid)){
 if(p.ProcessName=="explorer"&&text.ToString()=="Program Manager")return true;
 result.Add(new AppChoice{handle=h.ToInt64(),pid=pid,name=p.ProcessName,title=text.ToString(),image=AppIcon(p)});
 }
 }catch{}
 return true;
 },IntPtr.Zero);
 return result.OrderBy(x=>x.name).ToList();
 }
 int FindGame(out IntPtr h){
 if(chosen!=null&&chosen.name==Get("game")){
 h=new IntPtr(chosen.handle);if(chosen.Alive())return chosen.pid;
 if(On("window")&&!On("auto")){h=IntPtr.Zero;return 0;}
 chosen=null;
 }
 h=IntPtr.Zero;if(Get("game")=="")return 0;
 foreach(var p in Process.GetProcessesByName(Get("game")))using(p)try{if(p.Id!=OwnPid&&p.MainWindowHandle!=IntPtr.Zero){h=p.MainWindowHandle;return p.Id;}}catch{}
 return 0;
 }
 void AutoCheck(){
 if(selecting||editing||finishing||changing)return;
 if(video!=null){
 if((automatic||On("window"))&&!TargetAlive()){
 if(paused){if(!RestoreWindow())Finish();}
 else Reconnect();
 }
 return;
 }
 if(!On("auto")||!registered)return;
 IntPtr h;int pid=FindGame(out h);
 if(pid==seenPid)return;seenPid=pid;
 if(pid!=0){Toggle();automatic=video!=null;}
 }
 bool TargetAlive(){
 int pid;return targetWindow!=IntPtr.Zero&&IsWindow(targetWindow)&&GetWindowThreadProcessId(targetWindow,out pid)!=0&&pid==gamePid;
 }
 Rectangle region,regionScreen;
 bool selecting;
 class RegionPicker:Form {
 Point start;bool dragging;
 public Rectangle area;
 public RegionPicker(Rectangle bounds){
 FormBorderStyle=FormBorderStyle.None;StartPosition=FormStartPosition.Manual;Bounds=bounds;
 TopMost=true;ShowInTaskbar=false;Cursor=Cursors.Cross;DoubleBuffered=true;
 BackColor=Color.Black;Opacity=.55;TransparencyKey=Color.Magenta;
 KeyDown+=delegate(object o,KeyEventArgs e){if(e.KeyCode==Keys.Escape)Close();};
 MouseDown+=delegate(object o,MouseEventArgs e){if(e.Button!=MouseButtons.Left){Close();return;}start=e.Location;dragging=true;Capture=true;};
 MouseMove+=delegate(object o,MouseEventArgs e){
 if(!dragging)return;
 int x=Math.Max(0,Math.Min(Width,e.X)),y=Math.Max(0,Math.Min(Height,e.Y));
 area=new Rectangle(Math.Min(start.X,x),Math.Min(start.Y,y),Math.Abs(x-start.X)&~1,Math.Abs(y-start.Y)&~1);Invalidate();};
 MouseUp+=delegate{dragging=false;Capture=false;if(area.Width>=160&&area.Height>=120)DialogResult=DialogResult.OK;else{area=Rectangle.Empty;Invalidate();}};
 }
 protected override void OnPaint(PaintEventArgs e){
 var g=e.Graphics;
 if(area.Width>0){g.FillRectangle(Brushes.Magenta,area);g.DrawRectangle(Pens.White,area);}
 string label=area.Width>0?area.Width+" × "+area.Height:"Выдели область от 160 × 120   ·   Esc — отмена";
 TextRenderer.DrawText(g,label,SystemFonts.CaptionFont,new Point(20,18),Color.White,Color.Black);
 }
 }
 void PickArea(){
 if(selecting||video!=null||On("window"))return;
 selecting=true;StopPeek();Hide();
 try{
 var bounds=Screens()[screen.SelectedIndex].Bounds;
 using(var picker=new RegionPicker(bounds)){
 if(picker.ShowDialog()==DialogResult.OK){region=picker.area;regionScreen=bounds;}
 }
 }finally{selecting=false;Reveal();Push();}
 }
 string ProfileKey {get{return "profile."+Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(Get("game").ToLowerInvariant())).TrimEnd('=');}}
 void SaveProfile(){
 opt[ProfileKey]=String.Join(",",mode.SelectedIndex,audio.Checked?1:0,microphone.Checked?1:0,AudioSource,On("mini")?1:0);
 Persist();Note("Профиль сохранён · "+Get("game"));
 }
 void LoadProfile(){
 var v=Get(ProfileKey).Split(',');
 if(v.Length!=5||!v.All(x=>x.Length==1&&x[0]>='0'&&x[0]<='4'))return;
 mode.SelectedIndex=int.Parse(v[0]);audio.Checked=v[1]=="1";microphone.Checked=v[2]=="1";
 opt["appSource"]=v[3];opt["mini"]=v[4];Save();Note("Применён профиль · "+Get("game"));
 }
 class MiniBar:Form{
 public Label timer=new Label{Dock=DockStyle.Left,Width=94,TextAlign=ContentAlignment.MiddleCenter,Cursor=Cursors.SizeAll,Text="● 00:00:00"};
 public Button pause;
 protected override bool ShowWithoutActivation{get{return true;}}
 protected override CreateParams CreateParams{get{var c=base.CreateParams;c.ExStyle|=0x08000000|0x80;return c;}}
 public MiniBar(Clip owner){
 FormBorderStyle=FormBorderStyle.None;StartPosition=FormStartPosition.Manual;ShowInTaskbar=false;TopMost=true;
 BackColor=Color.FromArgb(32,34,39);ForeColor=Color.White;Font=new Font("Segoe UI",9);ClientSize=new Size(244,36);
 Controls.Add(timer);Point offset=Point.Empty;
 timer.MouseDown+=delegate(object o,MouseEventArgs e){offset=e.Location;};
 timer.MouseMove+=delegate(object o,MouseEventArgs e){if(e.Button==MouseButtons.Left)Location=new Point(Cursor.Position.X-offset.X,Cursor.Position.Y-offset.Y);};
 pause=Add("Пауза",94,84,delegate{owner.PauseVideo();});
 Add("Стоп",178,66,delegate{owner.Toggle(true);}).ForeColor=Color.LightSalmon;
 }
 Button Add(string text,int x,int w,EventHandler click){
 var b=new Button{Text=text,Left=x,Width=w,Height=36,FlatStyle=FlatStyle.Flat,TabStop=false};
 b.FlatAppearance.BorderSize=0;b.Click+=click;Controls.Add(b);return b;
 }
 }
 MiniBar mini;
 class Overlay:Form{
 public Overlay(){FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;TopMost=true;BackColor=Color.FromArgb(22,25,42);ForeColor=Color.White;Size=new Size(130,34);}
 protected override bool ShowWithoutActivation{get{return true;}}
 protected override CreateParams CreateParams{get{var c=base.CreateParams;c.ExStyle|=0x08000000|0x80|0x20;return c;}}
 protected override void OnPaint(PaintEventArgs e){TextRenderer.DrawText(e.Graphics,Text,Font,ClientRectangle,ForeColor,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);}
 }
 [StructLayout(LayoutKind.Sequential)]
 struct PointerInfo {public int size,flags;public IntPtr handle;public Point position;}
 [DllImport("user32.dll")] static extern bool GetCursorInfo(ref PointerInfo info);
 class PointerOverlay:Overlay{
 readonly Timer tick=new Timer{Interval=16};
 readonly Clip owner;
 public PointerOverlay(Clip owner){
 this.owner=owner;
 StartPosition=FormStartPosition.Manual;
 Size=Cursors.Arrow.Size;
 BackColor=TransparencyKey=Color.Magenta;
 tick.Tick+=delegate{UpdatePointer();};
 tick.Start();
 }
 void UpdatePointer(){
 var p=new PointerInfo{size=Marshal.SizeOf(typeof(PointerInfo))};
 // Не меняем системный счётчик ShowCursor и не рисуем поверх видимого курсора.
 bool ok=GetCursorInfo(ref p);
 var area=owner.adjustedBounds;
 bool game=owner.adjustedWindow!=IntPtr.Zero&&!owner.paused&&GetForegroundWindow()==owner.adjustedWindow&&
 area.Contains(p.position);
 bool draw=ok&&((p.flags==0&&owner.On("pointer"))||(game&&p.flags==1&&owner.Get("fullscreenFix","1")=="1"));
 if(!draw){if(Visible)Hide();return;}
 Point next=p.position;
 next.Offset(-Cursors.Arrow.HotSpot.X,-Cursors.Arrow.HotSpot.Y);
 if(Location!=next)Location=next;
 if(!Visible)Show();
 }
 protected override void OnPaint(PaintEventArgs e){Cursors.Arrow.Draw(e.Graphics,ClientRectangle);}
 protected override void Dispose(bool disposing){if(disposing)tick.Dispose();base.Dispose(disposing);}
 }
 PointerOverlay pointer;
 void StartHud(){
 if(On("pointer")||(On("window")&&Get("fullscreenFix","1")=="1"))pointer=new PointerOverlay(this);
 if(On("mini")){
 mini=new MiniBar(this);
 var work=(On("window")?Screen.FromHandle(targetWindow):Screens()[screen.SelectedIndex]).WorkingArea;
 mini.Location=new Point(work.Right-mini.Width-18,work.Top+18);
 if(SetWindowDisplayAffinity(mini.Handle,0x11))mini.Show();else{mini.Dispose();mini=null;Note("Не удалось скрыть панель от захвата");}
 return;}
 if(!On("hud"))return;
 var target=On("window")?Screen.FromHandle(targetWindow):Screens()[Math.Min(screen.SelectedIndex,Screens().Length-1)];
 hud=new Overlay{Font=new Font("Segoe UI Semibold",11),Location=new Point(target.Bounds.Right-150,target.Bounds.Top+22),Text="●  00:00:00"};
 if(!SetWindowDisplayAffinity(hud.Handle,0x11)){hud.Dispose();hud=null;return;}
 hud.Show();
 }
 void DisplayTick(){
 if(mini!=null){mini.timer.Text=(paused?"Ⅱ ":"● ")+clock.Elapsed.ToString(@"hh\:mm\:ss");mini.pause.Text=paused?"Продолжить":"Пауза";mini.pause.Enabled=!changing;}

 if(hud!=null){hud.Text=(paused?"Ⅱ  ":"●  ")+clock.Elapsed.ToString(@"hh\:mm\:ss");hud.ForeColor=paused?Color.Gold:Color.LightPink;hud.Invalidate();}

 }
 void UpdateOverlay(){
 if(paused||finishing)return;
 string text=On("stamp")?DateTime.Now.ToString("dd.MM.yyyy HH:mm:ss"):"";
 if(On("inputs")&&TargetAlive()&&GetForegroundWindow()==targetWindow){
 int[] codes={87,65,83,68,32,16,17,1,2,4};
 string[] labels={"W","A","S","D","Space","Shift","Ctrl","ЛКМ","ПКМ","СКМ"};
 for(int i=0;i<codes.Length;i++)if(GetAsyncKeyState(codes[i])<0)text+="  ["+labels[i]+"]";
 }
 if(text==overlayText)return;
 try{File.WriteAllText(prefix+".txt.new",text,new System.Text.UTF8Encoding(false));File.Replace(prefix+".txt.new",prefix+".txt",null);overlayText=text;}catch(IOException){}
 }
 [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(Point point,uint flags);
 [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h,out Rectangle rect);
 [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr h,System.Text.StringBuilder name,int size);
 string monitorDevice,windowClass,sourceFilter;
 Size frameSize;
 int retries;
 static string ClassOf(IntPtr h){
 var name=new System.Text.StringBuilder(256);
 GetClassName(h,name,name.Capacity);
 return name.ToString();
 }

 // Некоторые игры пересоздают HWND при смене режима. Не переключаемся на другое приложение.
 bool RestoreWindow(){
 if(TargetAlive()&&IsWindowVisible(targetWindow))return true;
 var candidates=new List<IntPtr>();
 EnumWindows(delegate(IntPtr h,IntPtr data){
 int pid;
 if(IsWindowVisible(h)&&GetWindowThreadProcessId(h,out pid)!=0&&pid==gamePid&&
    ClassOf(h)==windowClass&&(GetWindowLong(h,-20)&0x80)==0)candidates.Add(h);
 return true;
 },IntPtr.Zero);
 if(candidates.Count!=1)return false;
 bool wasAdjusted=adjustedWindow==targetWindow;
 RestoreGameBounds();adjustAttempts=0;nextAdjustment=0;
 targetWindow=candidates[0];
 NativeRect replacement;
 if(wasAdjusted&&GetWindowRect(targetWindow,out replacement)&&replacement.Bounds==adjustedBounds)
 adjustedWindow=targetWindow;
 if(chosen!=null)chosen.handle=targetWindow.ToInt64();
 return true;
 }

 [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h,out NativeRect rect);
 [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int w,int height,uint flags);
 [StructLayout(LayoutKind.Sequential)]
 struct NativeRect {
 public int left,top,right,bottom;
 public Rectangle Bounds {get{return Rectangle.FromLTRB(left,top,right,bottom);}}
 }
 IntPtr adjustedWindow;
 Rectangle originalBounds,adjustedBounds;
 long nextAdjustment;
 int adjustAttempts;

 static bool ResizeForCapture(IntPtr h,Rectangle b){
 // SWP_NOZORDER | SWP_NOACTIVATE | SWP_NOOWNERZORDER | SWP_ASYNCWINDOWPOS
 return SetWindowPos(h,IntPtr.Zero,b.X,b.Y,b.Width,b.Height,0x4214);
 }
 void RestoreGameBounds(){
 if(adjustedWindow==IntPtr.Zero)return;
 NativeRect r;
 if(adjustedWindow==targetWindow&&TargetAlive()&&GetWindowRect(targetWindow,out r)&&r.Bounds==adjustedBounds)
 ResizeForCapture(targetWindow,originalBounds);
 adjustedWindow=IntPtr.Zero;
 }
 void CheckFullscreen(){
 if(!On("window")||Get("fullscreenFix","1")!="1"||!TargetAlive()||IsIconic(targetWindow))return;
 NativeRect r;
 if(!GetWindowRect(targetWindow,out r))return;
 if(adjustedWindow==targetWindow&&r.Bounds==adjustedBounds)return;
 if(GetForegroundWindow()!=targetWindow||clock.ElapsedMilliseconds<nextAdjustment)return;
 var bounds=Screen.FromHandle(targetWindow).Bounds;
 if(r.Bounds!=bounds){adjustAttempts=0;adjustedWindow=IntPtr.Zero;return;}
 if(adjustAttempts>=2)return;
 // При прямом выводе на монитор WGC иногда получает только первый кадр.
 // Выступ за границы на пиксель возвращает композицию окна через DWM.
 originalBounds=bounds;
 adjustedBounds=Rectangle.Inflate(bounds,0,1);
 nextAdjustment=clock.ElapsedMilliseconds+1800;
 adjustAttempts++;
 if(ResizeForCapture(targetWindow,adjustedBounds))adjustedWindow=targetWindow;
 }
 string VideoFilter(int fps,bool first){
 string target;
 if(On("window")){
 if(first){
 Rectangle client;
 if(IsIconic(targetWindow)||!GetClientRect(targetWindow,out client)||client.Width<2||client.Height<2)
 throw new Exception("Разверни окно перед началом записи.");
 windowClass=ClassOf(targetWindow);
 frameSize=new Size(client.Width&~1,client.Height&~1);
 }
 CheckFullscreen();
 target="hwnd="+targetWindow.ToInt64();
 }else{
 var display=first?Screens()[screen.SelectedIndex]:Screens().FirstOrDefault(s=>s.DeviceName==monitorDevice);
 if(display==null)throw new Exception("Экран отключён.");
 var bounds=display.Bounds;
 var handle=MonitorFromPoint(new Point(bounds.Left+bounds.Width/2,bounds.Top+bounds.Height/2),0);
 if(handle==IntPtr.Zero)throw new Exception("Не найден выбранный монитор.");
 target="hmonitor="+handle.ToInt64();
 if(first){monitorDevice=display.DeviceName;frameSize=bounds.Size;}
 if(!region.IsEmpty){
 if(bounds!=regionScreen)throw new Exception("Экран изменился. Выбери область заново.");
 frameSize=region.Size;
 target+=":crop_left="+region.Left+":crop_top="+region.Top+":crop_right="+(bounds.Width-region.Right)+":crop_bottom="+(bounds.Height-region.Bottom);
 }
 }
 // Размер всех частей должен совпадать для concat без перекодирования.
 return "gfxcapture="+target+":capture_cursor=1:output_fmt=bgra:width="+frameSize.Width+
        ":height="+frameSize.Height+":max_framerate="+(On("window")?fps*2:fps)+":resize_mode=scale_aspect";
 }

 void RefreshFilter(){
 var next=VideoFilter(FrameRate(mode.SelectedIndex),false);
 sourceArgs=sourceArgs.Replace(sourceFilter,next);
 sourceFilter=next;
 }

 async void Reconnect(){
 if(changing||finishing||video==null||paused)return;
 if(retries>=3){Finish();return;}
 retries++;
 changing=true;
 clock.Stop();
 status.Text="Восстанавливаю захват…";
 var old=video;
 bool restarted=false;
 try{
 await Task.Run(delegate{
 if(!old.HasExited)try{old.StandardInput.WriteLine("q");}catch{}
 desktop.Pause();voice.Pause();Wait(old);
 });
 if(!gotFrame&&parts.Count>0&&(!File.Exists(parts.Last())||new FileInfo(parts.Last()).Length<=1000)){
 Clean(parts.Last());parts.RemoveAt(parts.Count-1);
 }
 for(int attempt=0;attempt<16&&!stopRequested&&!closing;attempt++){
 await Task.Delay(250);
 if(stopRequested||closing)break;
 if((On("window")||automatic)&&!RestoreWindow())continue;
 if(!On("window")&&!Screens().Any(s=>s.DeviceName==monitorDevice))continue;
 RefreshFilter();
 video=StartPart();
 old.Dispose();
 clock.Start();
 if(audio.Checked)StartSound(desktop,false);
 if(microphone.Checked)StartSound(voice,true);
 status.Text="● Запись    "+key.Text+" — стоп";
 restarted=true;
 break;
 }
 }catch(Exception e){errors+=e.Message+Environment.NewLine;}
 finally{
 changing=false;
 if(!restarted||stopRequested||closing){stopRequested=false;Finish();}
 }
 }
 string CaptureSource(int fps,int modeIndex){
 automatic=false;paused=false;parts.Clear();
 gamePid=FindGame(out targetWindow);
 if((On("window")||AudioSource==1||On("inputs"))&&gamePid==0)throw new Exception("Сначала запусти выбранную игру или измени источник в настройках.");
 retries=0;
 nextAdjustment=0;adjustAttempts=0;
 sourceFilter=VideoFilter(fps,true);
 string src=sourceFilter;
 if(On("window"))src+=",fps="+fps;
 bool draw=On("inputs")||On("stamp");
 if(draw||modeIndex>=3){
 src+=",hwdownload,format=bgra";
 if(modeIndex>=3)src+=",scale=-2:720:flags=bicubic";
 src+=",format=yuv420p";
 if(draw){
 overlayText=" ";File.WriteAllText(prefix+".txt"," ");UpdateOverlay();
 inputTimer=new Timer{Interval=On("inputs")?40:400};inputTimer.Tick+=delegate{UpdateOverlay();};inputTimer.Start();
 string file=(prefix+".txt").Replace("\\","/").Replace(":","\\:").Replace("'","'\\''");
 src+=",drawtext=fontfile='C\\:/Windows/Fonts/segoeui.ttf':textfile='"+file+"':reload=1:expansion=none:fontsize=23:fontcolor=white:x=20:y=h-55:box=1:boxcolor=black@0.60:boxborderw=7";
 }
 }
 return src;
 }
 bool gotFrame;long startedPart;
 Process StartPart(){
 gotFrame=false;startedPart=clock.ElapsedMilliseconds;
 string path=prefix+(parts.Count==0?"":".part"+parts.Count.ToString("D4"))+".mkv";
 var proc=Run(sourceArgs+Quote(path),true);parts.Add(path);return proc;
 }
 bool changing;
 async void PauseVideo(){
 if(video==null||finishing||changing)return;
 if(paused){
 if(On("window")&&!RestoreWindow()){Finish();return;}
 try{
 RefreshFilter();var old=video;video=StartPart();old.Dispose();paused=false;clock.Start();
 if(audio.Checked)StartSound(desktop,false);if(microphone.Checked)StartSound(voice,true);
 status.Text="● Запись    "+key.Text+" — стоп";
 }catch(Exception e){MessageBox.Show(this,e.Message);}
 return;
 }
 if(video.HasExited||!gotFrame)return;
 changing=true;paused=true;clock.Stop();
 try{
 var current=video;try{current.StandardInput.WriteLine("q");}catch{}
 await Task.Run(delegate{desktop.Pause();voice.Pause();Wait(current);});
 RestoreGameBounds();adjustAttempts=0;nextAdjustment=0;
 status.Text="Пауза   ·   "+Shortcut(3);NotifyRecording("Пауза записи",Shortcut(3)+" — продолжить",false);
 }finally{changing=false;if(closing||stopRequested){stopRequested=false;Finish();}}
 }
 bool stopRequested;
 void Mark(){
 if(video==null||finishing||paused)return;
 try{File.AppendAllText(prefix+".marks",((long)clock.Elapsed.TotalMilliseconds)+Environment.NewLine);
 tray.ShowBalloonTip(1300,"Закладка добавлена",clock.Elapsed.ToString(@"hh\:mm\:ss"),ToolTipIcon.Info);
 status.Text="★  Метка   "+clock.Elapsed.ToString(@"hh\:mm\:ss");}catch(Exception e){MessageBox.Show(e.Message);}
 }
 void EndVisuals(){
 RestoreGameBounds();
 if(pointer!=null){pointer.Dispose();pointer=null;}
 if(mini!=null){mini.Dispose();mini=null;}
 if(inputTimer!=null){inputTimer.Dispose();inputTimer=null;}
 if(hud!=null){hud.Dispose();hud=null;}
 }
 string JoinParts(string[] set,string basePath){
 var good=set.Where(f=>File.Exists(f)&&new FileInfo(f).Length>1000).ToArray();
 if(good.Length==0)throw new Exception("Не найдено кадров для сохранения.");
 if(good.Length==1)return good[0];
 var manifest=basePath+".concat";var joined=basePath+".joined.mkv";Clean(joined);
 File.WriteAllLines(manifest,good.Select(f=>"file '"+Path.GetFileName(f).Replace("'","'\\''")+"'"),new System.Text.UTF8Encoding(false));
 Execute("-f concat -safe 0 -i "+Quote(manifest)+" -map 0:v -c copy "+Quote(joined));
 File.Delete(manifest);return joined;
 }
 void Execute(string args){
 using(var proc=Run("-nostdin "+args)){proc.WaitForExit();if(proc.ExitCode!=0)throw new Exception("FFmpeg не смог обработать видео. Исходник сохранён.");}
 }
 static void Clean(string file){try{if(File.Exists(file))File.Delete(file);}catch{}}
}
