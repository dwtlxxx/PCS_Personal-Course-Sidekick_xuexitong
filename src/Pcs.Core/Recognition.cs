using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace CoursePilot {
 // Image-only recognizers. Every result remains in the original client pixel coordinates.
 public static class Recognition {
  public static string[] SupportedMethods { get { return new[]{"gray","color","edge","binary"}; } }
  public static bool IsSupported(string method){return Array.IndexOf(SupportedMethods,(method??"gray").ToLowerInvariant())>=0;}
  sealed class Pixels { public int W,H; public byte[] Data; }
  sealed class Candidate { public int X,Y; public double Score; }
  sealed class ColorSamples {public int[] X,Y;public byte[] Value;public double[] Centered;public int Count;public double Variance;}
  static readonly double[] Scales={1,.95,1.05,.9,1.1,.8,1.2};
  static MatchResult Empty(){return new MatchResult{Found=false,Score=0,Bounds=Rectangle.Empty};}
  static Pixels Read(Bitmap bitmap){
   using(var copy=new Bitmap(bitmap.Width,bitmap.Height,PixelFormat.Format24bppRgb)){
    using(var graphics=Graphics.FromImage(copy)){graphics.Clear(Color.White);graphics.DrawImageUnscaled(bitmap,0,0);}
    BitmapData locked=copy.LockBits(new Rectangle(Point.Empty,copy.Size),ImageLockMode.ReadOnly,PixelFormat.Format24bppRgb);
    try{var result=new Pixels{W=copy.Width,H=copy.Height,Data=new byte[checked(copy.Width*copy.Height*3)]};for(int y=0;y<copy.Height;y++)Marshal.Copy(IntPtr.Add(locked.Scan0,y*locked.Stride),result.Data,y*copy.Width*3,copy.Width*3);return result;}finally{copy.UnlockBits(locked);}
   }
  }
  static Pixels Resize(Pixels source,int w,int h){
   if(source.W==w&&source.H==h)return source;
   var result=new Pixels{W=w,H=h,Data=new byte[checked(w*h*3)]};double sx=(double)source.W/w,sy=(double)source.H/h;
   for(int y=0;y<h;y++){double fy=Math.Max(0,Math.Min(source.H-1,(y+.5)*sy-.5));int ya=(int)fy,yb=Math.Min(source.H-1,ya+1);double dy=fy-ya;
    for(int x=0;x<w;x++){double fx=Math.Max(0,Math.Min(source.W-1,(x+.5)*sx-.5));int xa=(int)fx,xb=Math.Min(source.W-1,xa+1);double dx=fx-xa;
     for(int c=0;c<3;c++){double a=source.Data[(ya*source.W+xa)*3+c]*(1-dx)+source.Data[(ya*source.W+xb)*3+c]*dx,b=source.Data[(yb*source.W+xa)*3+c]*(1-dx)+source.Data[(yb*source.W+xb)*3+c]*dx;result.Data[(y*w+x)*3+c]=(byte)Math.Round(a*(1-dy)+b*dy);}
    }
   }return result;
  }
  static Pixels Crop(Pixels source,Rectangle roi){var result=new Pixels{W=roi.Width,H=roi.Height,Data=new byte[checked(roi.Width*roi.Height*3)]};for(int y=0;y<roi.Height;y++)Buffer.BlockCopy(source.Data,((y+roi.Y)*source.W+roi.X)*3,result.Data,y*roi.Width*3,roi.Width*3);return result;}
  static Bitmap Transform(Bitmap image,bool edge){
   Pixels source=Read(image);int count=source.W*source.H;var gray=new byte[count];for(int i=0;i<count;i++)gray[i]=(byte)((source.Data[i*3]*29+source.Data[i*3+1]*150+source.Data[i*3+2]*77)>>8);
   var values=new byte[count];
   if(edge){
    // Replicate border samples, so a crop has no artificial frame introduced around it.
    for(int y=0;y<source.H;y++)for(int x=0;x<source.W;x++){
     int xa=Math.Max(0,x-1),xb=Math.Min(source.W-1,x+1),ya=Math.Max(0,y-1),yb=Math.Min(source.H-1,y+1),w=source.W;
     int gx=-gray[ya*w+xa]+gray[ya*w+xb]-2*gray[y*w+xa]+2*gray[y*w+xb]-gray[yb*w+xa]+gray[yb*w+xb];
     int gy=-gray[ya*w+xa]-2*gray[ya*w+x]-gray[ya*w+xb]+gray[yb*w+xa]+2*gray[yb*w+x]+gray[yb*w+xb];
     values[y*w+x]=(byte)Math.Min(255,(Math.Abs(gx)+Math.Abs(gy))/4);
    }
   }else{
    var histogram=new int[256];double totalSum=0;for(int i=0;i<count;i++){histogram[gray[i]]++;totalSum+=gray[i];}
    long leftCount=0;double leftSum=0,best=-1;int cutoff=127;
    for(int n=0;n<256;n++){leftCount+=histogram[n];leftSum+=(double)n*histogram[n];if(leftCount==0||leftCount==count)continue;double d=leftSum/leftCount-(totalSum-leftSum)/(count-leftCount),variance=leftCount*(double)(count-leftCount)*d*d;if(variance>best){best=variance;cutoff=n;}}
    for(int i=0;i<count;i++)values[i]=(byte)(gray[i]<=cutoff?0:255);
   }
   var output=new Bitmap(source.W,source.H,PixelFormat.Format24bppRgb);BitmapData bits=output.LockBits(new Rectangle(Point.Empty,output.Size),ImageLockMode.WriteOnly,PixelFormat.Format24bppRgb);
   try{var row=new byte[Math.Abs(bits.Stride)];for(int y=0;y<source.H;y++){for(int x=0;x<source.W;x++)row[x*3]=row[x*3+1]=row[x*3+2]=values[y*source.W+x];Marshal.Copy(row,0,IntPtr.Add(bits.Scan0,y*bits.Stride),row.Length);}}finally{output.UnlockBits(bits);}return output;
  }
  static void Validate(Bitmap scene,Bitmap template,double threshold,double referenceScale){
   if(scene==null||template==null)throw new ArgumentNullException("image","画面和模板不能为空，请重新截图。");
   if(scene.Width<2||scene.Height<2||template.Width<2||template.Height<2||(long)scene.Width*scene.Height>40000000||(long)template.Width*template.Height>40000000)throw new ArgumentException("识别图片尺寸无效或超过 4000 万像素，请缩小截图。");
   if(Double.IsNaN(threshold)||Double.IsInfinity(threshold)||threshold<0||threshold>1)throw new ArgumentOutOfRangeException("threshold","识别阈值须为 0 到 1 之间的数字。");
   if(Double.IsNaN(referenceScale)||Double.IsInfinity(referenceScale)||referenceScale<=0||referenceScale>8)throw new ArgumentOutOfRangeException("referenceScale","缩放比须大于 0 且不超过 8，请重新标定。");
  }
  public static MatchResult Match(Bitmap scene,Bitmap template,Rectangle roi,double threshold,double referenceScale,string method){
   method=(method??"gray").ToLowerInvariant();if(!IsSupported(method))throw new ArgumentException("未知识别方式："+method+"。请选择灰度、彩色、边缘或二值识别。");
   Validate(scene,template,threshold,referenceScale);
   if(roi.Width<0||roi.Height<0)throw new ArgumentException("识别区域宽高不能为负数，请重新框选。");
   if(method=="gray")return Vision.Match(scene,template,roi,threshold,referenceScale);
   Rectangle region=roi==Rectangle.Empty?new Rectangle(Point.Empty,scene.Size):Rectangle.Intersect(roi,new Rectangle(Point.Empty,scene.Size));if(region.Width<2||region.Height<2)return Empty();
   if(method=="color")return MatchColor(scene,template,region,threshold,referenceScale);
   // Crop before thresholding: unrelated portions of a page cannot change the binary cutoff.
   using(Bitmap cropped=scene.Clone(region,PixelFormat.Format24bppRgb))using(Bitmap preparedScene=Transform(cropped,method=="edge"))using(Bitmap preparedTemplate=Transform(template,method=="edge")){
    MatchResult result;
    if(method=="edge"&&template.Width>=12&&template.Height>=12){
     // The crop boundary has no surrounding pixels. Ignore this two-pixel rim during
     // edge matching so a changed page background cannot introduce a false frame.
     using(Bitmap inner=preparedTemplate.Clone(new Rectangle(2,2,template.Width-4,template.Height-4),PixelFormat.Format24bppRgb)){
      result=Vision.Match(preparedScene,inner,Rectangle.Empty,threshold,referenceScale);
      if(!result.Bounds.IsEmpty){double sx=(double)result.Bounds.Width/inner.Width,sy=(double)result.Bounds.Height/inner.Height;result.Bounds=new Rectangle(result.Bounds.X-(int)Math.Round(2*sx),result.Bounds.Y-(int)Math.Round(2*sy),(int)Math.Round(template.Width*sx),(int)Math.Round(template.Height*sy));}
     }
    }else result=Vision.Match(preparedScene,preparedTemplate,Rectangle.Empty,threshold,referenceScale);
    if(!result.Bounds.IsEmpty){result.Bounds.Offset(region.Location);if(!region.Contains(result.Bounds))result.Found=false;}return result;
   }
  }
  static ColorSamples MakeColorSamples(Pixels template,int grid){
   int gx=Math.Min(grid,template.W),gy=Math.Min(grid,template.H),count=gx*gy;var samples=new ColorSamples{X=new int[count],Y=new int[count],Value=new byte[count*3],Centered=new double[count*3],Count=count};var sum=new double[3];int index=0;
   for(int j=0;j<gy;j++)for(int i=0;i<gx;i++){int x=gx==1?0:i*(template.W-1)/(gx-1),y=gy==1?0:j*(template.H-1)/(gy-1);samples.X[index]=x;samples.Y[index]=y;for(int c=0;c<3;c++){byte v=template.Data[(y*template.W+x)*3+c];samples.Value[index*3+c]=v;sum[c]+=v;}index++;}
   for(int i=0;i<count;i++)for(int c=0;c<3;c++){double d=samples.Value[i*3+c]-sum[c]/count;samples.Centered[i*3+c]=d;samples.Variance+=d*d;}return samples;
  }
  static double ColorScore(Pixels scene,ColorSamples samples,int x,int y){
   if(samples.Variance<samples.Count*12)return 0;
   double sum0=0,sum1=0,sum2=0,squares=0,dot=0;long error=0;
   for(int i=0;i<samples.Count;i++){int a=((y+samples.Y[i])*scene.W+x+samples.X[i])*3,b=i*3;int v0=scene.Data[a],v1=scene.Data[a+1],v2=scene.Data[a+2];sum0+=v0;sum1+=v1;sum2+=v2;squares+=v0*v0+v1*v1+v2*v2;dot+=v0*samples.Centered[b]+v1*samples.Centered[b+1]+v2*samples.Centered[b+2];error+=Math.Abs(v0-samples.Value[b])+Math.Abs(v1-samples.Value[b+1])+Math.Abs(v2-samples.Value[b+2]);}
   double variance=squares-(sum0*sum0+sum1*sum1+sum2*sum2)/samples.Count;if(variance<samples.Count*12)return 0;
   // A mostly-white template must still match the arrangement of its text/icon.
   // Absolute RGB distance alone would otherwise give blank white regions high scores.
   double structure=Math.Max(0,Math.Min(1,dot/Math.Sqrt(variance*samples.Variance))),color=Math.Max(0,1-error/(samples.Count*3*150.0));return structure*color;
  }
  static bool HasDetail(Pixels p){
   int n=p.W*p.H;double variance=0;for(int c=0;c<3;c++){double sum=0,sq=0;for(int i=0;i<n;i++){double value=p.Data[i*3+c];sum+=value;sq+=value*value;}double mean=sum/n;variance+=sq/n-mean*mean;}return variance>=48;
  }
  static void Retain(List<Candidate> list,int x,int y,double score,int radius,int limit){
   if(score<.15)return;for(int i=0;i<list.Count;i++)if(Math.Abs(list[i].X-x)<radius&&Math.Abs(list[i].Y-y)<radius){if(score>list[i].Score)list[i]=new Candidate{X=x,Y=y,Score=score};return;}
   if(list.Count<limit){list.Add(new Candidate{X=x,Y=y,Score=score});return;}int worst=0;for(int i=1;i<list.Count;i++)if(list[i].Score<list[worst].Score)worst=i;if(score>list[worst].Score)list[worst]=new Candidate{X=x,Y=y,Score=score};
  }
  static MatchResult MatchColor(Bitmap scene,Bitmap template,Rectangle roi,double threshold,double referenceScale){
   var watch=Stopwatch.StartNew();Pixels original=Read(template);if(!HasDetail(original))return Empty();Pixels full=Crop(Read(scene),roi);double shrink=Math.Max(1,Math.Max(roi.Width,roi.Height)/640.0);shrink=Math.Min(shrink,Math.Max(1,Math.Min(template.Width,template.Height)*referenceScale/12.0));
   Pixels coarse=Resize(full,Math.Max(2,(int)Math.Round(full.W/shrink)),Math.Max(2,(int)Math.Round(full.H/shrink)));MatchResult best=Empty();var sizes=new HashSet<string>();
   foreach(double scale in Scales){
    int w=(int)Math.Round(original.W*referenceScale*scale),h=(int)Math.Round(original.H*referenceScale*scale);if(w<4||h<4||w>full.W||h>full.H||!sizes.Add(w+"x"+h))continue;
    Pixels complete=Resize(original,w,h),small=Resize(complete,Math.Max(3,(int)Math.Round(w/shrink)),Math.Max(3,(int)Math.Round(h/shrink)));if(small.W>coarse.W||small.H>coarse.H)continue;
    int lastX=coarse.W-small.W,lastY=coarse.H-small.H,step=Math.Max(1,(int)Math.Ceiling(Math.Sqrt((lastX+1.0)*(lastY+1)/180000.0)));var candidates=new List<Candidate>();ColorSamples sparse=MakeColorSamples(small,8),dense=MakeColorSamples(complete,12),verify=MakeColorSamples(complete,Math.Min(128,Math.Max(w,h)));
    for(int y=0;;y=Math.Min(lastY,y+step)){
     for(int x=0;;x=Math.Min(lastX,x+step)){Retain(candidates,x,y,ColorScore(coarse,sparse,x,y),Math.Max(2,Math.Min(small.W,small.H)/6),24);if(x==lastX)break;}
     if(watch.ElapsedMilliseconds>7000)throw new InvalidOperationException("彩色识别超过 7 秒。请框选更小的识别区域，或使用灰度识别。");if(y==lastY)break;
    }
    var refined=new List<Candidate>();foreach(Candidate c in candidates){int cx=(int)Math.Round(c.X*shrink),cy=(int)Math.Round(c.Y*shrink),radius=Math.Max(2,(int)Math.Ceiling((step+1)*shrink));
     for(int y=Math.Max(0,cy-radius);y<=Math.Min(full.H-h,cy+radius);y++)for(int x=Math.Max(0,cx-radius);x<=Math.Min(full.W-w,cx+radius);x++)Retain(refined,x,y,ColorScore(full,dense,x,y),2,12);
    }
    // Sparse grids can produce equal scores one pixel apart on flat-colored buttons.
    // Verify neighboring pixels densely instead of accepting the sparse tie position.
    foreach(Candidate c in refined)for(int y=Math.Max(0,c.Y-2);y<=Math.Min(full.H-h,c.Y+2);y++)for(int x=Math.Max(0,c.X-2);x<=Math.Min(full.W-w,c.X+2);x++){double score=ColorScore(full,verify,x,y);if(score>best.Score){best.Score=score;best.Bounds=new Rectangle(x+roi.X,y+roi.Y,w,h);best.Found=score>=threshold;}}
    if(best.Score>.9999)break;
   }return best;
  }
 }
}
