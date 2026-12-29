using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Diagnostics;
using System.Windows.Forms;
using System.Collections.Generic;
using System.Runtime.InteropServices;
partial class Clip {
 static readonly string prefs=Path.Combine(root,"options.txt");
 Dictionary<string,string> opt=new Dictionary<string,string>();
 string Get(string name,string fallback=""){string v;return opt.TryGetValue(name,out v)?v:fallback;}
 bool On(string name){return Get(name)=="1";}
 int Num(string name,int fallback=0){int v;return int.TryParse(Get(name),out v)?v:fallback;}
 void Persist(){File.WriteAllLines(prefs,opt.Select(k=>k.Key+"="+k.Value));}
 string Space(){
 try{return "Свободно "+(new DriveInfo(Path.GetPathRoot(folder)).AvailableFreeSpace/1073741824d).ToString("0.0")+" ГБ";}catch{return "Диск недоступен";}
 }
 string[] combos={"F8","F9","F10","Ctrl + F8","Ctrl + Shift + R","Ctrl + F9","Ctrl + F10","Ctrl + F7","Ctrl + F6","F6","F7","Alt + F6","Alt + F7","Alt + F8","Shift + F8","Shift + F9","Shift + F10","Ctrl + F11","Ctrl + F12"};
 int[] defaults={0,5,6,7,8};
 string[] commands={"Старт / стоп","Звук системы","Микрофон","Пауза / продолжить","Закладка"};
 int KeyIndex(int i){return i==0?key.SelectedIndex:Num("hot"+i,defaults[i]);}
 string Shortcut(int i){return combos[KeyIndex(i)];}
 bool Register(int id,int k){
 string s=combos[k];uint mod=0x4000;
 if(s.Contains("Ctrl"))mod|=2;if(s.Contains("Shift"))mod|=4;if(s.Contains("Alt"))mod|=1;
 return RegisterHotKey(Handle,id,mod,(uint)(Keys)Enum.Parse(typeof(Keys),s.Split(' ').Last()));
 }
 void InitOptions(){
 try{if(File.Exists(prefs))foreach(string line in File.ReadAllLines(prefs)){int i=line.IndexOf('=');if(i>0)opt[line.Substring(0,i)]=line.Substring(i+1);}
 }catch(IOException){}
 for(int i=1;i<5;i++)if(KeyIndex(i)<0||KeyIndex(i)>=combos.Length)opt.Remove("hot"+i);
 folder=Get("folder",folder);
 keys=combos;
 }

 void InitTools(){
  var m=tray.ContextMenuStrip;
 m.Items.Insert(2,new ToolStripMenuItem("Пауза / продолжить",null,delegate{PauseVideo();}));
 m.Items.Insert(3,new ToolStripMenuItem("Поставить закладку",null,delegate{Mark();}));
 m.Items.Insert(4,new ToolStripMenuItem("Настройки",null,delegate{Reveal();Settings();}));
 var auto=new Timer{Interval=2000};auto.Tick+=delegate{AutoCheck();};auto.Start();
 FormClosed+=delegate{auto.Dispose();};
 }
 bool editing;

 void Settings(){Reveal();if(video==null)pending="settings";Send(new{type="go",value="settings"});}
}
