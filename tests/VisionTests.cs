using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using CoursePilot;

class VisionTests {
 [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr context);
 [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
 static int failed,passed;static System.Text.StringBuilder report=new System.Text.StringBuilder();
 static void Check(string name,Action test){var timer=Stopwatch.StartNew();try{test();passed++;Write("PASS "+name+" ("+timer.ElapsedMilliseconds+" ms)");}catch(Exception ex){failed++;Write("FAIL "+name+": "+ex.Message);}}
 static void Write(string text){Console.WriteLine(text);report.AppendLine(text);}
 static void Assert(bool yes,string message){if(!yes)throw new Exception(message);}
 static Bitmap Pattern(int w,int h){var b=new Bitmap(w,h);var rng=new Random(7123);using(Graphics g=Graphics.FromImage(b)){g.Clear(Color.WhiteSmoke);for(int i=0;i<50;i++)using(var brush=new SolidBrush(Color.FromArgb(rng.Next(20,235),rng.Next(20,235),rng.Next(20,235))))g.FillRectangle(brush,rng.Next(w-5),rng.Next(h-5),rng.Next(3,12),rng.Next(3,12));using(var pen=new Pen(Color.Black,2)){g.DrawRectangle(pen,1,1,w-3,h-3);g.DrawLine(pen,3,h-6,w-4,5);}}return b;}
 static Bitmap Scene(Bitmap t,int w,int h,int x,int y){var b=new Bitmap(w,h);using(Graphics g=Graphics.FromImage(b)){g.Clear(Color.White);g.DrawImageUnscaled(t,x,y);}return b;}
 static Bitmap Resize(Bitmap b,double scale){var o=new Bitmap((int)Math.Round(b.Width*scale),(int)Math.Round(b.Height*scale));using(Graphics g=Graphics.FromImage(o)){g.InterpolationMode=InterpolationMode.HighQualityBilinear;g.DrawImage(b,0,0,o.Width,o.Height);}return o;}
 static void Found(MatchResult r,int x,int y,int tolerance){Assert(r.Found,"not found; score="+r.Score);Assert(Math.Abs(r.Bounds.X-x)<=tolerance&&Math.Abs(r.Bounds.Y-y)<=tolerance,"wrong bounds "+r.Bounds+" score="+r.Score);}
 [STAThread]
 static int Main(string[] args){
  try{SetProcessDpiAwarenessContext(new IntPtr(-4));}catch(EntryPointNotFoundException){}
  Write("Vision / Native verification "+DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
  using(var template=Pattern(72,42)){
   Check("positive exact template and position",delegate{using(var scene=Scene(template,560,330,227,141)){var r=Vision.Match(scene,template,Rectangle.Empty,.88,1);Found(r,227,141,0);Assert(r.Score>.999,"exact score "+r.Score);}});
   Check("negative independent noise",delegate{using(var scene=new Bitmap(420,280)){var rng=new Random(812);for(int y=0;y<scene.Height;y++)for(int x=0;x<scene.Width;x++){int n=rng.Next(256);scene.SetPixel(x,y,Color.FromArgb(n,n,n));}Assert(!Vision.Match(scene,template,Rectangle.Empty,.88,1).Found,"false positive");}});
   Check("scaled 1.2x reference",delegate{using(var t=Resize(template,1.2))using(var scene=Scene(t,640,360,319,171)){Found(Vision.Match(scene,template,Rectangle.Empty,.86,1.2),319,171,1);}});
   Check("scaled 0.8x automatic search",delegate{using(var t=Resize(template,.8))using(var scene=Scene(t,520,320,153,81)){Found(Vision.Match(scene,template,Rectangle.Empty,.85,1),153,81,1);}});
   Check("ROI excludes real match",delegate{using(var scene=Scene(template,560,330,300,200))Assert(!Vision.Match(scene,template,new Rectangle(0,0,180,180),.88,1).Found,"ROI leak");});
   Check("ROI clipping and absolute result coordinates",delegate{using(var scene=Scene(template,560,330,11,22)){Found(Vision.Match(scene,template,new Rectangle(-100,-100,300,300),.88,1),11,22,0);}});
   Check("right and bottom boundary match",delegate{using(var scene=Scene(template,560,330,488,288))Found(Vision.Match(scene,template,Rectangle.Empty,.88,1),488,288,0);});
   Check("template larger than ROI returns not found",delegate{using(var scene=Scene(template,560,330,0,0))Assert(!Vision.Match(scene,template,new Rectangle(0,0,8,8),.88,1).Found,"oversize should fail");});
   Check("completely out of bounds ROI",delegate{using(var scene=Scene(template,560,330,0,0))Assert(!Vision.Match(scene,template,new Rectangle(700,700,20,20),.88,1).Found,"outside bounds should fail");});
   Check("invalid threshold rejected",delegate{bool rejected=false;try{Vision.Match(template,template,Rectangle.Empty,Double.NaN,1);}catch(ArgumentOutOfRangeException){rejected=true;}Assert(rejected,"NaN accepted");});
  }
  Check("flat template cannot falsely match",delegate{using(var t=new Bitmap(64,36))using(var scene=new Bitmap(400,240)){using(Graphics g=Graphics.FromImage(t))g.Clear(Color.White);using(Graphics g=Graphics.FromImage(scene))g.Clear(Color.White);Assert(!Vision.Match(scene,t,Rectangle.Empty,.8,1).Found,"flat match");Assert(Native.IsBlank(scene),"blank detection failed");}});
  Check("Difference exact/range/size",delegate{using(var a=new Bitmap(100,70))using(var b=new Bitmap(100,70))using(var small=new Bitmap(10,10)){using(Graphics g=Graphics.FromImage(a))g.Clear(Color.Black);using(Graphics g=Graphics.FromImage(b))g.Clear(Color.White);Assert(Vision.Difference(a,a)==0,"identical");Assert(Vision.Difference(a,b)>.99,"black white");Assert(Vision.Difference(a,small)==1,"size");}});
  string image=Environment.GetEnvironmentVariable("PCS_REF_IMAGE")??"";
  if(image.Length>0&&File.Exists(image))using(var scene=Vision.LoadImage(image)){
   // Original 1881 x 1349 user reference. These rectangles are verified visually from that source.
   Check("actual Chaoxing submit button",delegate{Rectangle area=new Rectangle(770,1154,65,43);using(var t=scene.Clone(area,PixelFormat.Format24bppRgb)){var r=Vision.Match(scene,t,Rectangle.Empty,.90,1);Found(r,area.X,area.Y,1);Write("  screenshot bounds="+r.Bounds+" score="+r.Score.ToString("F5"));}});
   Check("actual Chaoxing whole-page 1.25x scaling",delegate{Rectangle area=new Rectangle(770,1154,65,43);using(var t=scene.Clone(area,PixelFormat.Format24bppRgb))using(var scaled=Resize(scene,1.25)){Found(Vision.Match(scaled,t,Rectangle.Empty,.88,1.25),(int)Math.Round(area.X*1.25),(int)Math.Round(area.Y*1.25),2);}});
   Check("actual Chaoxing next button with ROI",delegate{Rectangle area=new Rectangle(719,1267,137,56);using(var t=scene.Clone(area,PixelFormat.Format24bppRgb)){Found(Vision.Match(scene,t,new Rectangle(500,1150,600,199),.90,1),area.X,area.Y,1);}});
   Check("Chinese-path load does not keep original file locked",delegate{string file=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"中文路径测试.png");using(var temp=Pattern(40,30))temp.Save(file,ImageFormat.Png);using(var loaded=Vision.LoadImage(file)){using(var stream=new FileStream(file,FileMode.Open,FileAccess.ReadWrite,FileShare.None)){Assert(loaded.Width==40,"load width");}}});
  }
  Check("Native invalid handle gives actionable Chinese error",delegate{bool rejected=false;try{Native.GetClientSize(IntPtr.Zero);}catch(InvalidOperationException ex){rejected=ex.Message.Contains("重新选择");}Assert(rejected,"invalid handle not rejected");});
  if(args.Length>0&&args[0]=="--native")RunNativeIntegration();
  Write("RESULT: "+passed+" passed, "+failed+" failed.");File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"vision-test-report.txt"),report.ToString(),new System.Text.UTF8Encoding(true));return failed==0?0:1;
 }
 static void RunNativeIntegration(){
  try{SetProcessDpiAwarenessContext(new IntPtr(-4));}catch(EntryPointNotFoundException){}
  Application.EnableVisualStyles();
  using(var form=new Form())using(var panel=new Panel())using(var button=new Button())using(var edit=new TextBox()){
   form.Text="CoursePilot 自动测试窗口（测试后自动关闭）";form.Size=new Size(520,340);form.StartPosition=FormStartPosition.CenterScreen;
   panel.Location=new Point(20,20);panel.Size=new Size(450,240);panel.BackColor=Color.WhiteSmoke;
   button.Text="点击验证";button.Location=new Point(30,110);button.Size=new Size(160,45);
   edit.Location=new Point(30,35);edit.Size=new Size(320,30);edit.Text="test";
   panel.Controls.Add(button);panel.Controls.Add(edit);form.Controls.Add(panel);int clicks=0,downs=0,ups=0;button.Click+=delegate{Interlocked.Increment(ref clicks);};button.MouseDown+=delegate{Interlocked.Increment(ref downs);};button.MouseUp+=delegate{Interlocked.Increment(ref ups);};
   form.Shown+=delegate{
    IntPtr hwnd=form.Handle;Size client=form.ClientSize;Rectangle position=form.Bounds;Point originalCursor=Cursor.Position;
    var thread=new Thread(delegate(){
     try{
      Thread.Sleep(350);Write("  target="+hwnd.ToInt64().ToString("X")+" foreground="+GetForegroundWindow().ToInt64().ToString("X"));
      Check("Native GetClientSize physical client size",delegate{Assert(Native.GetClientSize(hwnd)==client,"client size mismatch");});
      Check("Native PrintWindow only client content",delegate{using(Bitmap shot=Native.Capture(hwnd,CaptureMethod.PrintWindow)){Assert(shot.Size==client,"wrong screenshot size");Assert(!Native.IsBlank(shot),"empty screenshot");shot.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"native-test-window.png"),ImageFormat.Png);}});
      Check("Native Screen capture visible target",delegate{Native.Activate(hwnd);Assert(GetForegroundWindow()==hwnd,"activation did not acquire the real foreground");using(Bitmap shot=Native.Capture(hwnd,CaptureMethod.Screen))Assert(shot.Size==client,"wrong screen crop");});
      Point click=(Point)form.Invoke(new Func<Point>(()=>form.PointToClient(button.PointToScreen(new Point(button.Width/2,button.Height/2)))));
      Check("Native PostMessage nested child click",delegate{int old=clicks;Native.Click(hwnd,click,InputMethod.PostMessage);Thread.Sleep(180);Assert(clicks==old+1,"button Click missing; down="+downs+" up="+ups+" foreground="+GetForegroundWindow().ToInt64().ToString("X"));});
      Check("Native SendInput foreground click",delegate{int old=clicks;Native.Click(hwnd,click,InputMethod.SendInput);Thread.Sleep(180);Assert(clicks==old+1,"SendInput button click");});
      Check("Native WindowPos click restores bounds",delegate{int old=clicks;Native.Click(hwnd,click,InputMethod.PostMessageWindowPos);Thread.Sleep(180);Rectangle after=(Rectangle)form.Invoke(new Func<Rectangle>(delegate{return form.Bounds;}));Assert(clicks==old+1,"WindowPos button Click missing; down="+downs+" up="+ups+" foreground="+GetForegroundWindow().ToInt64().ToString("X"));Assert(after==position,"window was not restored");});
      Check("Native Unicode WM_CHAR input",delegate{form.Invoke(new Action(delegate{edit.Clear();edit.Focus();}));Native.TypeText(hwnd,"中文识别",InputMethod.PostMessage);Thread.Sleep(180);string value=(string)form.Invoke(new Func<string>(delegate{return edit.Text;}));Assert(value=="中文识别","Unicode text not received: "+value);});
      Check("Native Ctrl+A and Unicode SendInput",delegate{form.Invoke(new Action(delegate{edit.Focus();}));Native.KeyChord(hwnd,"CTRL+A",InputMethod.SendInput);Native.TypeText(hwnd,"输入测试",InputMethod.SendInput);Thread.Sleep(180);string value=(string)form.Invoke(new Func<string>(delegate{return edit.Text;}));Assert(value=="输入测试","Ctrl+A or Unicode failed: "+value);});
      Check("Native outside point is refused",delegate{bool no=false;try{Native.Click(hwnd,new Point(-1,50),InputMethod.PostMessage);}catch(InvalidOperationException){no=true;}Assert(no,"invalid click allowed");});
      Check("Native minimized screenshot is refused",delegate{form.Invoke(new Action(delegate{form.WindowState=FormWindowState.Minimized;}));try{Thread.Sleep(120);bool no=false;try{using(var shot=Native.Capture(hwnd,CaptureMethod.Screen)){} }catch(InvalidOperationException ex){no=ex.Message.Contains("最小化");}Assert(no,"minimized accepted");}finally{form.Invoke(new Action(delegate{form.WindowState=FormWindowState.Normal;}));Thread.Sleep(150);}});
      Check("Native covered screen capture is refused",delegate{Form overlay=null;form.Invoke(new Action(delegate{overlay=new Form();overlay.Text="截图遮挡测试";overlay.StartPosition=FormStartPosition.Manual;overlay.Bounds=new Rectangle(form.Left+80,form.Top+80,220,120);overlay.Show(form);}));try{Thread.Sleep(150);bool no=false;try{using(var shot=Native.Capture(hwnd,CaptureMethod.Screen)){} }catch(InvalidOperationException ex){no=ex.Message.Contains("遮挡");}Assert(no,"occlusion accepted");}finally{form.Invoke(new Action(delegate{overlay.Close();overlay.Dispose();}));}});
      Check("Native covered foreground click is refused",delegate{
       Form overlay=null;form.Invoke(new Action(delegate{Point screen=form.PointToScreen(click);overlay=new Form();overlay.Text="点击遮挡保护测试";overlay.StartPosition=FormStartPosition.Manual;overlay.Bounds=new Rectangle(screen.X-80,screen.Y-60,200,150);overlay.Show(form);}));
       try{Thread.Sleep(150);int old=clicks;bool no=false;try{Native.Click(hwnd,click,InputMethod.SendInput);}catch(InvalidOperationException ex){no=ex.Message.Contains("遮挡")||ex.Message.Contains("焦点");}Assert(no,"covered foreground click accepted");Thread.Sleep(120);Assert(clicks==old,"target received a click despite the covering window");}
       finally{form.Invoke(new Action(delegate{overlay.Close();overlay.Dispose();}));}
      });
      Check("Native activation still works after rejected click",delegate{Native.Activate(hwnd);Assert(GetForegroundWindow()==hwnd,"foreground identity lost after rejected click");});
      Check("Native temporary keep-awake release",delegate{Native.KeepAwake(true);Native.KeepAwake(false);});
     }catch(Exception ex){failed++;Write("FAIL Native integration setup: "+ex.Message);}
     finally{form.BeginInvoke(new Action(delegate{Cursor.Position=originalCursor;form.Close();}));}
    });thread.IsBackground=true;thread.Start();
   };
   Application.Run(form);
  }
 }
}

