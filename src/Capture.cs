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
 if((automatic||On("window"))&&!TargetAlive())Finish();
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
 void StartHud(){
 if(On("mini")){
 mini=new MiniBar(this);
 var work=(On("window")?Screen.FromHandle(targetWindow):Screens()[screen.SelectedIndex]).WorkingArea;
 mini.Location=new Point(work.Right-mini.Width-18,work.Top+18);
 if(SetWindowDisplayAffinity(mini.Handle,0x11))mini.Show();else{mini.Dispose();mini=null;Note("Не удалось скрыть панель от захвата");}
 return;}
 if(!On("hud"))return;
 var target=On("window")?Screen.FromHandle(targetWindow):Screen.AllScreens[Math.Min(screen.SelectedIndex,Screen.AllScreens.Length-1)];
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
 string CaptureSource(int fps,int modeIndex){
 automatic=false;paused=false;parts.Clear();
 gamePid=FindGame(out targetWindow);
 if((On("window")||AudioSource==1||On("inputs"))&&gamePid==0)throw new Exception("Сначала запусти выбранную игру или измени источник в настройках.");
 string src=On("window")?"gfxcapture=hwnd="+targetWindow.ToInt64()+":width=-2:height=-2:max_framerate="+fps+":resize_mode=scale_aspect":"ddagrab=output_idx="+screen.SelectedIndex+":framerate="+fps+":draw_mouse=1";
 if(!On("window")&&!region.IsEmpty){
 if(Screens()[screen.SelectedIndex].Bounds!=regionScreen)throw new Exception("Экран изменился. Выбери область заново.");
 src+=":offset_x="+region.X+":offset_y="+region.Y+":video_size="+region.Width+"x"+region.Height;}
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
 if(On("window")&&!TargetAlive()){Finish();return;}
 try{
 var old=video;video=StartPart();old.Dispose();paused=false;clock.Start();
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
