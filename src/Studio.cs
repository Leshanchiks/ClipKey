using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Windows.Forms;

using System.Drawing;
using System.Threading.Tasks;
using System.Globalization;
using System.Runtime.InteropServices;
partial class Clip {
 static string Side(string file,string ext){return Path.ChangeExtension(file,ext);}
 static bool Star(Movie m){return File.Exists(Side(m.path,"star"));}
 static string Dec(double value){return value.ToString("0.###",CultureInfo.InvariantCulture);}
 static string Clock(double seconds){return TimeSpan.FromSeconds(seconds).ToString(@"hh\:mm\:ss");}
 string extraMessage="";
 void PostProcess(string path,double duration){
 if(Num("split")>0&&duration>Num("split")*60)try{
 Execute("-i "+Quote(path)+" -map 0 -c copy -f segment -segment_time "+Num("split")*60+" -reset_timestamps 1 "+Quote(Path.ChangeExtension(path,null)+" — %03d.mp4"));
 }catch{extraMessage+=" · Ошибка деления";}
 if(On("compress")&&new FileInfo(path).Length>Num("limit",25)*1000000L)try{Export(path,0,duration,Num("limit",25));}catch{extraMessage+=" · Копия не создана";}
 }
 string Export(string input,double lo,double hi,int mb){
 double duration=hi-lo;
 int kb=mb>0?(int)Math.Min(14000,mb*7600d/duration-112):6000;
 string dest=Path.Combine(Path.GetDirectoryName(input),Path.GetFileNameWithoutExtension(input)+" — "+(mb>0?mb+" МБ":"фрагмент")+" "+DateTime.Now.ToString("HHmmssfff")+".mp4");
 string temp=dest+".tmp";
 try{
 for(int i=0;i<4;i++){
 if(kb<60)throw new Exception("Слишком маленький лимит. Выбери больший размер или сократи фрагмент.");
 string scale=kb<450?"scale=-2:min(360\\,ih)":kb<1500?"scale=-2:min(720\\,ih)":"scale=trunc(iw/2)*2:trunc(ih/2)*2";
 Execute("-ss "+Dec(lo)+" -i "+Quote(input)+" -t "+Dec(duration)+" -map 0:v:0 -map 0:a:0? -vf "+Quote(scale)+" -c:v h264_nvenc -preset p4 -b:v "+kb+"k -maxrate "+kb+"k -bufsize "+kb+"k -pix_fmt yuv420p -c:a aac -b:a 96k -movflags +faststart -f mp4 "+Quote(temp));
 long bytes=new FileInfo(temp).Length;
 if(mb<=0||bytes<=mb*1000000L){File.Move(temp,dest);return dest;}
 kb=(int)(kb*mb*900000d/bytes);File.Delete(temp);
 }
 throw new Exception("Не удалось уложиться в лимит. Оригинал сохранён.");
 }finally{Clean(temp);}
 }
 int RecoverFiles(string[] sources){
 int ok=0;
  foreach(string file in sources)try{
 string stem=Path.ChangeExtension(file,null);
 var files=new[]{file}.Concat(Directory.GetFiles(folder,Path.GetFileName(stem)+".part*.mkv").OrderBy(x=>x)).ToArray();
 string src=JoinParts(files,stem+".repair");
 string dest=stem+".mp4";string tmp=stem+"."+Guid.NewGuid().ToString("N")+".mp4";
 var a=new Track{file=stem+".aac"};var m=new Track{file=stem+".mic.aac"};
 if(File.Exists(stem+".sync")){
 var sync=File.ReadAllLines(stem+".sync");
 if(sync.Length>=2){long.TryParse(sync[0],out a.offset);long.TryParse(sync[1],out m.offset);}
 }
 try{Execute(Mix(src,tmp,false,a,m,true));File.Move(tmp,dest);}
 catch{Clean(tmp);Execute("-i "+Quote(src)+" -map 0:v -c copy "+Quote(tmp));File.Move(tmp,dest);}
 if(src.EndsWith(".joined.mkv"))Clean(src);
 ok++;
 }catch{}

 return ok;
 }
 async void Recover(Form owner){
 if(video!=null)return;
 string[] sources;
 try{Directory.CreateDirectory(folder);
 sources=Directory.GetFiles(folder,"ClipKey *.mkv").Where(p=>!p.EndsWith(".joined.mkv")&&!Path.GetFileName(p).Contains(".part")&&!File.Exists(Side(p,"mp4"))).ToArray();
 }catch(Exception e){MessageBox.Show(owner,e.Message);return;}
 if(sources.Length==0){MessageBox.Show(owner,"Прерванных записей нет.");return;}
 if(MessageBox.Show(owner,"Попробовать восстановить записей: "+sources.Length+"?","ClipKey",MessageBoxButtons.YesNo)!=DialogResult.Yes)return;
 int ok=0;
 owner.Enabled=false;
 try{await Task.Run(delegate{
 ok=RecoverFiles(sources); });}finally{owner.Enabled=true;}
 MessageBox.Show(owner,"Восстановлено "+ok+" из "+sources.Length+". Проверь видео и звук. Исходники оставлены.");
 }
}
