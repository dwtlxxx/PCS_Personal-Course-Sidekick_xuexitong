using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using CoursePilot;

class MethodTests {
 [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr context);
 static int failed,passed;static System.Text.StringBuilder report=new System.Text.StringBuilder();
 static void Write(string value){Console.WriteLine(value);report.AppendLine(value);}
 static void Test(string name,Action action){var sw=Stopwatch.StartNew();try{action();passed++;Write("PASS "+name+" ("+sw.ElapsedMilliseconds+" ms)");}catch(Exception ex){failed++;Write("FAIL "+name+": "+ex.Message);}}
 static void Assert(bool condition,string message){if(!condition)throw new Exception(message);}
 static void Throws(Action action,string text){bool caught=false;try{action();}catch(ArgumentException ex){caught=ex.Message.Contains(text);}catch(InvalidOperationException ex){caught=ex.Message.Contains(text);}Assert(caught,"expected actionable error containing "+text);}
 static Bitmap Template(){var b=new Bitmap(70,44);using(Graphics g=Graphics.FromImage(b)){g.Clear(Color.FromArgb(225,235,245));using(var fill=new SolidBrush(Color.FromArgb(40,105,185)))g.FillRectangle(fill,5,5,58,33);g.FillEllipse(Brushes.White,10,10,19,19);g.FillPolygon(Brushes.Gold,new[]{new Point(36,12),new Point(55,22),new Point(36,32)});g.DrawLine(Pens.Black,6,39,59,39);}return b;}
 static Bitmap Scene(Bitmap template,int x,int y){var b=new Bitmap(360,240);using(Graphics g=Graphics.FromImage(b)){g.Clear(Color.FromArgb(245,245,245));g.FillRectangle(Brushes.LightGray,5,5,84,24);g.DrawImageUnscaled(template,x,y);}return b;}
 static Bitmap Resize(Bitmap source,double scale){var b=new Bitmap((int)Math.Round(source.Width*scale),(int)Math.Round(source.Height*scale));using(Graphics g=Graphics.FromImage(b)){g.InterpolationMode=InterpolationMode.HighQualityBilinear;g.DrawImage(source,new Rectangle(Point.Empty,b.Size));}return b;}
 static Bitmap Brightness(Bitmap source,int amount){var b=new Bitmap(source.Width,source.Height);for(int y=0;y<b.Height;y++)for(int x=0;x<b.Width;x++){Color c=source.GetPixel(x,y);b.SetPixel(x,y,Color.FromArgb(Math.Max(0,Math.Min(255,c.R+amount)),Math.Max(0,Math.Min(255,c.G+amount)),Math.Max(0,Math.Min(255,c.B+amount))));}return b;}
 static void Found(MatchResult match,int x,int y,int tolerance){Assert(match.Found,"not found score="+match.Score.ToString("F4"));Assert(Math.Abs(match.Bounds.X-x)<=tolerance&&Math.Abs(match.Bounds.Y-y)<=tolerance,"wrong location "+match.Bounds+" score="+match.Score.ToString("F4"));}
 [STAThread] static int Main(string[] args){
  try{SetProcessDpiAwarenessContext(new IntPtr(-4));}catch(EntryPointNotFoundException){}
  Write("CSP 1.1 Recognition and input method verification "+DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
  using(Bitmap template=Template()){
   foreach(string id in Recognition.SupportedMethods){string method=id;
    Test(method+" exact template",delegate{using(var scene=Scene(template,173,121))Found(Recognition.Match(scene,template,Rectangle.Empty,.88,1,method),173,121,0);});
    Test(method+" bounded ROI / original pixel coordinates",delegate{using(var scene=Scene(template,173,121))Found(Recognition.Match(scene,template,new Rectangle(140,90,130,90),.86,1,method),173,121,0);});
    Test(method+" ROI excludes target",delegate{using(var scene=Scene(template,173,121))Assert(!Recognition.Match(scene,template,new Rectangle(0,0,110,100),.88,1,method).Found,"matched outside ROI");});
    Test(method+" reference scale 1.2",delegate{using(var scaled=Resize(template,1.2))using(var scene=Scene(scaled,173,121))Found(Recognition.Match(scene,template,Rectangle.Empty,.75,1.2,method),173,121,2);});
    Test(method+" automatic scale .8",delegate{using(var scaled=Resize(template,.8))using(var scene=Scene(scaled,173,121))Found(Recognition.Match(scene,template,Rectangle.Empty,.74,1,method),173,121,2);});
    Test(method+" moderate brightness difference",delegate{using(var bright=Brightness(template,-12))using(var scene=Scene(bright,173,121))Found(Recognition.Match(scene,template,Rectangle.Empty,.79,1,method),173,121,1);});
    Test(method+" invalid parameters",delegate{Throws(delegate{Recognition.Match(template,template,Rectangle.Empty,Double.NaN,1,method);},"阈值");Throws(delegate{Recognition.Match(template,template,new Rectangle(0,0,-1,20),.8,1,method);},"宽高");Throws(delegate{Recognition.Match(template,template,Rectangle.Empty,.8,Double.PositiveInfinity,method);},"缩放");});
    Test(method+" flat template is rejected",delegate{using(var flat=new Bitmap(30,20))using(var scene=new Bitmap(180,100)){using(Graphics g=Graphics.FromImage(flat))g.Clear(Color.Blue);using(Graphics g=Graphics.FromImage(scene))g.Clear(Color.Blue);Assert(!Recognition.Match(scene,flat,Rectangle.Empty,.8,1,method).Found,"flat template accepted");}});
   }
   Test("unknown method is rejected",delegate{Throws(delegate{Recognition.Match(template,template,Rectangle.Empty,.8,1,"not-real");},"未知");});
   Test("RGB rejects same-luminance color decoy",delegate{
    using(var target=new Bitmap(60,40))using(var decoy=new Bitmap(60,40))using(var scene=new Bitmap(350,200)){
     // The fill has nearly identical luminance; gray shape cannot distinguish these buttons.
     using(Graphics g=Graphics.FromImage(target)){g.Clear(Color.White);g.FillRectangle(Brushes.Red,4,4,52,32);g.FillRectangle(Brushes.White,18,12,5,16);}
     using(Graphics g=Graphics.FromImage(decoy)){g.Clear(Color.White);using(var brush=new SolidBrush(Color.FromArgb(0,131,0)))g.FillRectangle(brush,4,4,52,32);g.FillRectangle(Brushes.White,18,12,5,16);}
     using(Graphics g=Graphics.FromImage(scene)){g.Clear(Color.White);g.DrawImageUnscaled(decoy,25,60);g.DrawImageUnscaled(target,220,100);}
     Found(Recognition.Match(scene,target,Rectangle.Empty,.92,1,"color"),220,100,0);
     using(var decoyScene=Scene(decoy,100,100))Assert(!Recognition.Match(decoyScene,target,Rectangle.Empty,.90,1,"color").Found,"wrong hue accepted");
    }
   });
   Test("edge survives global inversion",delegate{using(var inverted=new Bitmap(template.Width,template.Height)){for(int y=0;y<template.Height;y++)for(int x=0;x<template.Width;x++){Color c=template.GetPixel(x,y);inverted.SetPixel(x,y,Color.FromArgb(255-c.R,255-c.G,255-c.B));}using(var scene=Scene(inverted,173,121))Found(Recognition.Match(scene,template,Rectangle.Empty,.82,1,"edge"),173,121,1);}});
   Test("color refuses blank area for sparse white text-button template",delegate{using(var sparse=new Bitmap(140,60))using(var blank=new Bitmap(360,240)){using(Graphics g=Graphics.FromImage(sparse)){g.Clear(Color.White);g.FillRectangle(Brushes.Black,60,25,3,10);g.FillRectangle(Brushes.Black,66,25,8,3);}using(Graphics g=Graphics.FromImage(blank))g.Clear(Color.White);Assert(!Recognition.Match(blank,sparse,Rectangle.Empty,.80,1,"color").Found,"white area falsely matched sparse content");}});
  }
  string image=Environment.GetEnvironmentVariable("PCS_REF_IMAGE")??"";
  if(image.Length>0&&File.Exists(image))using(var scene=Vision.LoadImage(image)){
   Rectangle area=new Rectangle(770,1154,65,43);using(var template=scene.Clone(area,PixelFormat.Format24bppRgb)){
    foreach(string id in Recognition.SupportedMethods){string method=id;Test(method+" supplied Chaoxing screenshot / submit button",delegate{Found(Recognition.Match(scene,template,new Rectangle(550,1050,440,200),.84,1,method),area.X,area.Y,2);});}
   }
  }
  if(Array.IndexOf(args,"--native")>=0)RunNative();
  Write("RESULT: "+passed+" passed, "+failed+" failed.");File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"method-test-report.txt"),report.ToString(),new System.Text.UTF8Encoding(true));return failed==0?0:1;
 }
 static void RunNative(){
  Application.EnableVisualStyles();using(var form=new Form())using(var panel=new Panel())using(var button=new Button())using(var plain=new Label()){
   form.Text="CSP 1.1 点击方案检验 — 仅测试此窗口";form.ClientSize=new Size(560,340);form.StartPosition=FormStartPosition.CenterScreen;
   panel.Location=new Point(25,25);panel.Size=new Size(500,280);panel.BackColor=Color.WhiteSmoke;
   button.Location=new Point(35,90);button.Size=new Size(250,65);button.Text="实际点击计数：0";button.Font=new Font("Microsoft YaHei UI",14);
   plain.Location=new Point(35,190);plain.Size=new Size(360,40);plain.Text="没有 InvokePattern 的普通文字区域";
   panel.Controls.Add(button);panel.Controls.Add(plain);form.Controls.Add(panel);int clicks=0;button.Click+=delegate{Interlocked.Increment(ref clicks);button.Text="实际点击计数："+clicks;};
   form.Shown+=delegate{
    IntPtr hwnd=form.Handle;Point cursor=Cursor.Position;Point point=new Point(130,145);var worker=new Thread(delegate(){
     try{Thread.Sleep(350);Native.Activate(hwnd);Thread.Sleep(150);
      foreach(string id in ExtraInput.SupportedMethods){string method=id;Test(method+" real nested child button invocation",delegate{int old=clicks;ExtraInput.Click(hwnd,point,method);Thread.Sleep(220);Assert(clicks==old+1,"expected one button invocation; before="+old+" after="+clicks);});}
      Test("cursor variants restore physical cursor position",delegate{foreach(string method in new[]{"post_cursor","send_cursor","mouse_event"}){Point before=Cursor.Position;ExtraInput.Click(hwnd,point,method);Thread.Sleep(150);Assert(Cursor.Position==before,method+" did not restore cursor");}});
      Test("UIA refuses unsupported element without coordinate fallback",delegate{int old=clicks;Throws(delegate{ExtraInput.Click(hwnd,new Point(160,230),"uia");},"不支持");Assert(clicks==old,"unexpected action");});
      Test("all methods reject outside client point",delegate{foreach(string method in ExtraInput.SupportedMethods)Throws(delegate{ExtraInput.Click(hwnd,new Point(-1,10),method);},"超出");});
      Test("all methods reject closed handle",delegate{foreach(string method in ExtraInput.SupportedMethods)Throws(delegate{ExtraInput.Click(IntPtr.Zero,point,method);},"已关闭");});
      Test("unknown input method rejected",delegate{Throws(delegate{ExtraInput.Click(hwnd,point,"unknown");},"未知");});
      Test("all methods reject minimized window",delegate{form.Invoke(new Action(delegate{form.WindowState=FormWindowState.Minimized;}));try{Thread.Sleep(150);foreach(string method in ExtraInput.SupportedMethods)Throws(delegate{ExtraInput.Click(hwnd,point,method);},"最小化");}finally{form.Invoke(new Action(delegate{form.WindowState=FormWindowState.Normal;form.Activate();}));Thread.Sleep(200);}});
      Test("native verification screenshot",delegate{Native.Activate(hwnd);using(var shot=Native.Capture(hwnd,CaptureMethod.PrintWindow)){Assert(!Native.IsBlank(shot),"blank capture");shot.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"method-test-window.png"),ImageFormat.Png);}});
     }catch(Exception ex){failed++;Write("FAIL integration setup: "+ex);}finally{form.BeginInvoke(new Action(delegate{Cursor.Position=cursor;form.Close();}));}
    });worker.IsBackground=true;worker.SetApartmentState(ApartmentState.MTA);worker.Start();
   };Application.Run(form);
  }
 }
}
