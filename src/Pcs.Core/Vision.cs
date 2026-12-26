using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

namespace CoursePilot {
 public static class Vision {
  // Original managed implementation: normalized cross correlation, sampled search and dense verification.
  // A coarse image is capped at 900 pixels per side, seven scales and 24 retained candidates per scale.
  const int MaxSide=900,MaxCandidates=24,MaxMilliseconds=7000;
  sealed class Gray { public int W,H;public byte[] Data; }
  sealed class Samples { public int[] X,Y;public double[] V;public double Variance;public int Count; }
  sealed class Candidate { public int X,Y;public double Score; }
  static Gray ReadGray(Bitmap source){
   var image=new Bitmap(source.Width,source.Height,PixelFormat.Format24bppRgb);
   try{using(Graphics g=Graphics.FromImage(image)){g.Clear(Color.White);g.DrawImageUnscaled(source,0,0);}
    var rect=new Rectangle(0,0,image.Width,image.Height);BitmapData bits=image.LockBits(rect,ImageLockMode.ReadOnly,PixelFormat.Format24bppRgb);
    try{var result=new Gray{W=image.Width,H=image.Height,Data=new byte[checked(image.Width*image.Height)]};var row=new byte[Math.Abs(bits.Stride)];
     for(int y=0;y<image.Height;y++){Marshal.Copy(IntPtr.Add(bits.Scan0,y*bits.Stride),row,0,row.Length);int dst=y*image.Width;for(int x=0;x<image.Width;x++){int o=x*3;result.Data[dst+x]=(byte)((row[o+2]*77+row[o+1]*150+row[o]*29)>>8);}}return result;
    }finally{image.UnlockBits(bits);}
   }finally{image.Dispose();}
  }
  static Gray Resize(Gray input,int width,int height){
   if(width==input.W&&height==input.H)return input;
   var output=new Gray{W=width,H=height,Data=new byte[checked(width*height)]};double sx=(double)input.W/width,sy=(double)input.H/height;
   for(int y=0;y<height;y++){double fy=Math.Max(0,Math.Min(input.H-1,(y+.5)*sy-.5));int y0=(int)fy,y1=Math.Min(input.H-1,y0+1);double dy=fy-y0;
    for(int x=0;x<width;x++){double fx=Math.Max(0,Math.Min(input.W-1,(x+.5)*sx-.5));int x0=(int)fx,x1=Math.Min(input.W-1,x0+1);double dx=fx-x0;
     double a=input.Data[y0*input.W+x0]*(1-dx)+input.Data[y0*input.W+x1]*dx,b=input.Data[y1*input.W+x0]*(1-dx)+input.Data[y1*input.W+x1]*dx;output.Data[y*width+x]=(byte)Math.Round(a*(1-dy)+b*dy);
    }
   }return output;
  }
  static Gray Crop(Gray input,Rectangle r){var output=new Gray{W=r.Width,H=r.Height,Data=new byte[checked(r.Width*r.Height)]};for(int y=0;y<r.Height;y++)Buffer.BlockCopy(input.Data,(r.Top+y)*input.W+r.Left,output.Data,y*r.Width,r.Width);return output;}
  static double Variance(Gray g){double sum=0,sq=0;foreach(byte v in g.Data){sum+=v;sq+=(double)v*v;}double mean=sum/g.Data.Length;return sq/g.Data.Length-mean*mean;}
  static Samples MakeSamples(Gray t,int grid,bool features){
   var xs=new List<int>();var ys=new List<int>();var used=new HashSet<int>();
   Action<int,int> add=delegate(int x,int y){int k=y*t.W+x;if(used.Add(k)){xs.Add(x);ys.Add(y);}};
   int gx=Math.Min(grid,t.W),gy=Math.Min(grid,t.H);
   for(int y=0;y<gy;y++)for(int x=0;x<gx;x++)add(gx==1?0:x*(t.W-1)/(gx-1),gy==1?0:y*(t.H-1)/(gy-1));
   if(features){
    // Local gradient extrema keep text and icon edges in sparse samples even when most pixels are white.
    for(int cy=0;cy<6;cy++)for(int cx=0;cx<6;cx++){int bx=-1,by=0,best=-1;
     int x1=Math.Max(1,cx*t.W/6),x2=Math.Min(t.W-1,(cx+1)*t.W/6),y1=Math.Max(1,cy*t.H/6),y2=Math.Min(t.H-1,(cy+1)*t.H/6);
     int hop=Math.Max(1,Math.Min(t.W,t.H)/100);
     for(int y=y1;y<y2;y+=hop)for(int x=x1;x<x2;x+=hop){int i=y*t.W+x;int gradient=Math.Abs(t.Data[i-1]-t.Data[i+1])+Math.Abs(t.Data[i-t.W]-t.Data[i+t.W]);if(gradient>best){best=gradient;bx=x;by=y;}}
     if(bx>=0&&best>10)add(bx,by);
    }
   }
   var s=new Samples{X=xs.ToArray(),Y=ys.ToArray(),V=new double[xs.Count],Count=xs.Count};double mean=0;
   for(int i=0;i<s.Count;i++)mean+=t.Data[s.Y[i]*t.W+s.X[i]];mean/=s.Count;
   for(int i=0;i<s.Count;i++){s.V[i]=t.Data[s.Y[i]*t.W+s.X[i]]-mean;s.Variance+=s.V[i]*s.V[i];}return s;
  }
  static double Score(Gray scene,Samples samples,int x,int y){
   if(samples.Variance<samples.Count*4)return -1;
   double sum=0,sq=0,dot=0;int origin=y*scene.W+x;
   for(int i=0;i<samples.Count;i++){double p=scene.Data[origin+samples.Y[i]*scene.W+samples.X[i]];sum+=p;sq+=p*p;dot+=p*samples.V[i];}
   double var=sq-sum*sum/samples.Count;if(var<samples.Count*4)return -1;return Math.Max(-1,Math.Min(1,dot/Math.Sqrt(var*samples.Variance)));
  }
  static void Retain(List<Candidate> candidates,int x,int y,double score,int radius,int limit){
   if(score<.12)return;
   for(int i=0;i<candidates.Count;i++)if(Math.Abs(candidates[i].X-x)<radius&&Math.Abs(candidates[i].Y-y)<radius){if(score>candidates[i].Score){candidates[i].X=x;candidates[i].Y=y;candidates[i].Score=score;}return;}
   if(candidates.Count<limit){candidates.Add(new Candidate{X=x,Y=y,Score=score});return;}
   int worst=0;for(int i=1;i<candidates.Count;i++)if(candidates[i].Score<candidates[worst].Score)worst=i;if(score>candidates[worst].Score)candidates[worst]=new Candidate{X=x,Y=y,Score=score};
  }
  static MatchResult Empty(){return new MatchResult{Found=false,Score=0,Bounds=Rectangle.Empty};}
  static void Validate(Bitmap image,string label){if(image==null)throw new ArgumentNullException(label,label+"不能为空。");if(image.Width<2||image.Height<2||(long)image.Width*image.Height>40000000)throw new ArgumentException(label+"尺寸无效或超过 4000 万像素。请使用普通窗口截图。");}
  public static Bitmap LoadImage(string path){
   if(String.IsNullOrWhiteSpace(path)||!File.Exists(path))throw new FileNotFoundException("找不到识别图片。请重新选择图片，或重新导入包含图片的任务包。",path);
   try{using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite))using(var raw=Image.FromStream(stream)){if((long)raw.Width*raw.Height>40000000)throw new ArgumentException("图片过大，请使用不超过 4000 万像素的截图。");return new Bitmap(raw);}}
   catch(ArgumentException ex){throw new InvalidOperationException("图片无法读取或尺寸过大。请换用有效的 PNG、JPEG 或 BMP 截图。",ex);}
  }
  public static MatchResult Match(Bitmap scene,Bitmap template,Rectangle roi,double threshold,double referenceScale){
   Validate(scene,"画面");Validate(template,"模板");
   if(Double.IsNaN(threshold)||Double.IsInfinity(threshold)||threshold<0||threshold>1)throw new ArgumentOutOfRangeException("threshold","识别阈值须为 0 到 1 之间的数字。");
   if(Double.IsNaN(referenceScale)||Double.IsInfinity(referenceScale)||referenceScale<=0||referenceScale>8)throw new ArgumentOutOfRangeException("referenceScale","分辨率缩放比须大于 0 且不超过 8；请重新标定。");
   var canvas=new Rectangle(0,0,scene.Width,scene.Height);if(roi==Rectangle.Empty)roi=canvas;else{if(roi.Width<0||roi.Height<0)throw new ArgumentException("识别区域宽高不能为负数，请重新框选。");roi=Rectangle.Intersect(canvas,roi);}
   if(roi.Width<2||roi.Height<2)return Empty();
   var watch=Stopwatch.StartNew();Gray originalTemplate=ReadGray(template);if(Variance(originalTemplate)<16)return Empty();
   Gray sceneFull=Crop(ReadGray(scene),roi);double shrink=Math.Max(1,Math.Max(roi.Width,roi.Height)/(double)MaxSide);
   // Preserve enough detail for tiny buttons; capped scan spacing still bounds the work at full resolution.
   shrink=Math.Min(shrink,Math.Max(1,Math.Min(template.Width,template.Height)*referenceScale/12.0));
   Gray coarseScene=Resize(sceneFull,Math.Max(2,(int)Math.Round(roi.Width/shrink)),Math.Max(2,(int)Math.Round(roi.Height/shrink)));
   var best=Empty();double[] factors={1,.95,1.05,.9,1.1,.8,1.2};var sizes=new HashSet<string>();
   foreach(double factor in factors){
    int w=(int)Math.Round(template.Width*referenceScale*factor),h=(int)Math.Round(template.Height*referenceScale*factor);
    if(w<4||h<4||w>roi.Width||h>roi.Height||!sizes.Add(w+"x"+h))continue;
    if(watch.ElapsedMilliseconds>MaxMilliseconds)throw new InvalidOperationException("识别超过 7 秒，搜索范围过大。请在任务编辑器框选较小的识别区域，或截取更清晰的按钮模板。");
    Gray fullTemplate=Resize(originalTemplate,w,h);int cw=Math.Max(3,(int)Math.Round(w/shrink)),ch=Math.Max(3,(int)Math.Round(h/shrink));if(cw>coarseScene.W||ch>coarseScene.H)continue;
    Gray smallTemplate=Resize(fullTemplate,cw,ch);Samples sparse=MakeSamples(smallTemplate,7,true);if(sparse.Variance<sparse.Count*4)continue;
    int lastX=coarseScene.W-cw,lastY=coarseScene.H-ch;
    int step=1;
    // At most approximately 900,000 candidate positions per scale, even on a huge ROI with a tiny template.
    step=Math.Max(step,(int)Math.Ceiling(Math.Sqrt((double)(lastX+1)*(lastY+1)/900000)));
    var candidates=new List<Candidate>();
    for(int y=0;;y=Math.Min(lastY,y+step)){
     for(int x=0;;x=Math.Min(lastX,x+step)){double score=Score(coarseScene,sparse,x,y);Retain(candidates,x,y,score,Math.Max(2,Math.Min(cw,ch)/5),MaxCandidates);if(x==lastX)break;}
     if(y==lastY)break;if((y&31)==0&&watch.ElapsedMilliseconds>MaxMilliseconds)throw new InvalidOperationException("图片搜索用时过长。请缩小识别区域，保持窗口分辨率与模板接近。");
    }
    Samples denseCoarse=MakeSamples(smallTemplate,16,false);var refined=new List<Candidate>();
    foreach(Candidate c in candidates){
     double local=-1;int bx=c.X,by=c.Y;
     for(int y=Math.Max(0,c.Y-step-1);y<=Math.Min(lastY,c.Y+step+1);y++)for(int x=Math.Max(0,c.X-step-1);x<=Math.Min(lastX,c.X+step+1);x++){double score=Score(coarseScene,denseCoarse,x,y);if(score>local){local=score;bx=x;by=y;}}
     Retain(refined,bx,by,local,Math.Max(2,Math.Min(cw,ch)/6),8);
    }
    Samples denseFull=MakeSamples(fullTemplate,32,false),quickFull=MakeSamples(fullTemplate,9,true);var finalCandidates=new List<Candidate>();
    foreach(Candidate c in refined){
     int cx=(int)Math.Round(c.X*shrink),cy=(int)Math.Round(c.Y*shrink),radius=Math.Max(2,(int)Math.Ceiling(shrink*2));
     int minX=Math.Max(0,cx-radius),maxX=Math.Min(roi.Width-w,cx+radius),minY=Math.Max(0,cy-radius),maxY=Math.Min(roi.Height-h,cy+radius);
     var localCandidates=new List<Candidate>();
     for(int y=minY;y<=maxY;y++)for(int x=minX;x<=maxX;x++)Retain(localCandidates,x,y,Score(sceneFull,quickFull,x,y),1,4);
     foreach(Candidate local in localCandidates)Retain(finalCandidates,local.X,local.Y,Score(sceneFull,denseFull,local.X,local.Y),1,5);
    }
    // Verify with every pixel for ordinary templates. For huge templates use an evenly spaced <=16k grid.
    Samples verify=MakeSamples(fullTemplate,Math.Min(128,Math.Max(w,h)),false);
    foreach(Candidate c in finalCandidates){double score=Score(sceneFull,verify,c.X,c.Y);if(score>best.Score){best.Score=score;best.Bounds=new Rectangle(roi.X+c.X,roi.Y+c.Y,w,h);best.Found=score>=threshold;}}
    if(best.Score>.9995)break;
   }
   best.Score=Math.Max(0,Math.Min(1,best.Score));return best;
  }
  // Conservative content guard, not a semantic question classifier. Large or distributed changes
  // fail even when they occupy a tiny fraction of a mostly white page. Only up to two compact
  // changes (a caret / a small pointer before and after moving) are tolerated.
  public static bool SameContent(Bitmap before,Bitmap after){
   Validate(before,"第一张图片");Validate(after,"第二张图片");if(before.Size!=after.Size)return false;
   double scale=Math.Min(1,1200.0/Math.Max(before.Width,before.Height));
   int w=Math.Max(2,(int)Math.Round(before.Width*scale)),h=Math.Max(2,(int)Math.Round(before.Height*scale));
   Gray a=Resize(ReadGray(before),w,h),b=Resize(ReadGray(after),w,h);
   const int block=16;int cols=(w+block-1)/block,rows=(h+block-1)/block,count=cols*rows;
   var counts=new int[count];var sums=new int[count];var left=new int[count];var right=new int[count];var top=new int[count];var bottom=new int[count];
   for(int i=0;i<count;i++){left[i]=w;top[i]=h;right[i]=-1;bottom[i]=-1;}
   int changed=0;
   for(int y=0;y<h;y++)for(int x=0;x<w;x++){
    int delta=Math.Abs(a.Data[y*w+x]-b.Data[y*w+x]);if(delta<20)continue;
    changed++;if(changed>800)return false;int i=(y/block)*cols+x/block;counts[i]++;sums[i]+=delta;
    left[i]=Math.Min(left[i],x);right[i]=Math.Max(right[i],x);top[i]=Math.Min(top[i],y);bottom[i]=Math.Max(bottom[i],y);
   }
   var seen=new bool[count];int components=0,total=0;
   for(int start=0;start<count;start++){
    if(seen[start]||counts[start]<3||sums[start]<90)continue;
    components++;if(components>2)return false;
    int pixels=0,minX=w,maxX=-1,minY=h,maxY=-1;var todo=new Queue<int>();todo.Enqueue(start);seen[start]=true;
    while(todo.Count>0){int i=todo.Dequeue();pixels+=counts[i];minX=Math.Min(minX,left[i]);maxX=Math.Max(maxX,right[i]);minY=Math.Min(minY,top[i]);maxY=Math.Max(maxY,bottom[i]);
     if(pixels>240||maxX-minX+1>32||maxY-minY+1>40)return false;
     int bx=i%cols,by=i/cols;for(int yy=Math.Max(0,by-1);yy<=Math.Min(rows-1,by+1);yy++)for(int xx=Math.Max(0,bx-1);xx<=Math.Min(cols-1,bx+1);xx++){
      int n=yy*cols+xx;if(!seen[n]&&counts[n]>=3&&sums[n]>=90){seen[n]=true;todo.Enqueue(n);}
     }
    }
    total+=pixels;if(total>480)return false;
   }
   return true;
  }
  public static double Difference(Bitmap before,Bitmap after){
   Validate(before,"第一张图片");Validate(after,"第二张图片");if(before.Size!=after.Size)return 1;
   Gray a=Resize(ReadGray(before),Math.Min(320,before.Width),Math.Min(240,before.Height)),b=Resize(ReadGray(after),Math.Min(320,after.Width),Math.Min(240,after.Height));
   double sum=0;for(int i=0;i<a.Data.Length;i++)sum+=Math.Abs(a.Data[i]-b.Data[i]);return Math.Max(0,Math.Min(1,sum/(a.Data.Length*255.0)));
  }
 }
}