using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;

namespace MEP_A_to_B {
 // This file deliberately uses only XYZ and .NET: exercised outside Revit by the tests.
 internal sealed class RouteBox {
  public XYZ Min, Max;
  public string Label;
  public RouteBox(XYZ min, XYZ max, string label = "obstacle") { Min=min; Max=max; Label=label; }
  public RouteBox Expanded(double margin) {
   var v=new XYZ(margin,margin,margin); return new RouteBox(Min-v,Max+v,Label);
  }
  public bool Hits(XYZ a, XYZ b) {
   double lo=0, hi=1;
   return Slab(a.X,b.X-a.X,Min.X,Max.X,ref lo,ref hi)
    && Slab(a.Y,b.Y-a.Y,Min.Y,Max.Y,ref lo,ref hi)
    && Slab(a.Z,b.Z-a.Z,Min.Z,Max.Z,ref lo,ref hi);
  }
  static bool Slab(double p,double d,double min,double max,ref double lo,ref double hi) {
   if(Math.Abs(d)<1e-10) return p>=min && p<=max;
   double t1=(min-p)/d,t2=(max-p)/d;
   lo=Math.Max(lo,Math.Min(t1,t2)); hi=Math.Min(hi,Math.Max(t1,t2)); return lo<=hi;
  }
 }

 internal static class RouteGeometry {
  public const double Epsilon=1e-6;
  static readonly double[] Angles={90,45,60,30,15,75,10,20,40,50,70,80};
  public static double Length(IList<XYZ> p) {
   double sum=0; for(int i=1;i<p.Count;i++) sum+=p[i].DistanceTo(p[i-1]); return sum;
  }
  public static bool LevelOrVertical(XYZ v) { return Math.Abs(v.Z)<Epsilon || Math.Sqrt(v.X*v.X+v.Y*v.Y)<Epsilon; }
  public static List<XYZ> Clean(IEnumerable<XYZ> points) {
   var p=new List<XYZ>();
   foreach(var q in points) if(p.Count==0 || q.DistanceTo(p.Last())>Epsilon) p.Add(q);
   for(int i=1;i<p.Count-1;) {
    if((p[i]-p[i-1]).Normalize().DotProduct((p[i+1]-p[i]).Normalize())>1-1e-10) p.RemoveAt(i); else i++;
   }
   return p;
  }
  static XYZ Rotate(XYZ v,double degrees) {
   double t=degrees*Math.PI/180; return new XYZ(v.X*Math.Cos(t)-v.Y*Math.Sin(t),v.X*Math.Sin(t)+v.Y*Math.Cos(t),0);
  }
  public static bool Valid(IList<XYZ> p,XYZ initial,XYZ final,double minRun) {
   if(p.Count<2) return false;
   var prev=initial.Normalize();
   for(int i=1;i<p.Count;i++) {
    var d=p[i]-p[i-1];
    if(d.DistanceTo(new XYZ(0,0,0))<minRun-Epsilon || !LevelOrVertical(d)) return false;
    double angle=prev.AngleTo(d)*180/Math.PI;
    if(angle>90.00001 || (angle>0.00001 && angle<2)) return false;
    prev=d.Normalize();
   }
   return final==null || prev.DotProduct(final.Normalize())>1-1e-8;
  }
  static int[] AngleCounts(IList<XYZ> p,XYZ initial) {
   var counts=new int[Angles.Length+1]; var prev=initial;
   for(int i=1;i<p.Count;i++) {
    var next=(p[i]-p[i-1]).Normalize(); double degrees=prev.AngleTo(next)*180/Math.PI;
    if(degrees>0.00001) {
     int rank=Angles.Length;
     for(int j=0;j<Angles.Length;j++) if(Math.Abs(degrees-Angles[j])<0.0001) {rank=j;break;}
     counts[rank]++;
    }
    prev=next;
   }
   return counts;
  }
  // Length is primary (1e-6 ft numerical tolerance). Angles never buy a longer route.
  public static int Compare(IList<XYZ> a,IList<XYZ> b,XYZ initial) {
   double delta=Length(a)-Length(b);
   var aa=AngleCounts(a,initial); var bb=AngleCounts(b,initial);
   for(int i=aa.Length-1;i>0;i--) if(aa[i]!=bb[i]) return aa[i].CompareTo(bb[i]);
   if(Math.Abs(delta)>Epsilon) return delta<0?-1:1; return a.Count.CompareTo(b.Count);
  }
  static IEnumerable<List<XYZ>> Candidates(XYZ start,XYZ direction,bool needsLead,XYZ end,XYZ targetDirection,double lead) {
   foreach(double factor in new[]{0.5,1.0,2.0}) {
    var exit=needsLead?start+direction*lead*factor:start;
    var entry=targetDirection==null?end:end+targetDirection*lead*factor;
    var above=new XYZ(entry.X,entry.Y,exit.Z);
    yield return Clean(new[]{start,exit,above,entry,end});
    yield return Clean(new[]{start,exit,new XYZ(entry.X,exit.Y,exit.Z),above,entry,end});
    yield return Clean(new[]{start,exit,new XYZ(exit.X,entry.Y,exit.Z),above,entry,end});
    var h=new XYZ(direction.X,direction.Y,0);
    if(h.DistanceTo(new XYZ(0,0,0))<Epsilon) h=new XYZ(1,0,0);
    var along=h.Normalize(); var across=new XYZ(-along.Y,along.X,0); var delta=above-exit;
    yield return Clean(new[]{start,exit,exit+along*delta.DotProduct(along),above,entry,end});
    yield return Clean(new[]{start,exit,exit+across*delta.DotProduct(across),above,entry,end});
    var starts=new List<double>{0}; foreach(var angle in Angles) {starts.Add(angle);starts.Add(-angle);}
    foreach(var firstAngle in starts) foreach(var bend in Angles) foreach(var sign in new[]{-1,1}) {
     var u=Rotate(along,firstAngle); var v=Rotate(u,bend*sign);
     double det=u.X*v.Y-u.Y*v.X; if(Math.Abs(det)<1e-10) continue;
     double first=(delta.X*v.Y-delta.Y*v.X)/det, second=(u.X*delta.Y-u.Y*delta.X)/det;
     if(first<lead/2 || second<lead/2) continue;
     yield return Clean(new[]{start,exit,exit+u*first,above,entry,end});
    }
   }
  }
  public static List<XYZ> Plan(XYZ start,XYZ direction,bool needsLead,XYZ end,XYZ targetDirection,
    double lead,IList<RouteBox> obstacles,double maxOffset) {
   if(targetDirection!=null && !LevelOrVertical(targetDirection)) throw new InvalidOperationException("Connector B bị nghiêng; ống cứng cần đầu nằm ngang hoặc đứng.");
   var candidates=Candidates(start,direction,needsLead,end,targetDirection,lead)
    .Where(p=>Valid(p,direction,targetDirection==null?null:-targetDirection,lead/2)).ToList();
   candidates.Sort((a,b)=>Compare(a,b,direction));
   List<XYZ> best=null;
   foreach(var candidate in candidates) {
    
    var routed=new List<XYZ>{candidate[0]}; bool failed=false;
    for(int i=1;i<candidate.Count;i++) {
     var leg=Avoid(candidate[i-1],candidate[i],obstacles,lead,maxOffset);
     if(leg==null) {failed=true;break;} routed.AddRange(leg.Skip(1));
    }
    if(failed) continue;
    routed=Clean(routed);
    if(!Valid(routed,direction,targetDirection==null?null:-targetDirection,lead/2)) continue;
    if(best==null || Compare(routed,best,direction)<0) best=routed;
   }
   if(best==null) throw new InvalidOperationException("Không tìm được tuyến đủ chỗ cho fitting và né clash trong giới hạn nâng/hạ. Thử đổi điểm dẫn đường hoặc tăng giới hạn nâng/hạ.");
   return best;
  }
  // Shortest path in a longitudinal/elevation visibility graph for each horizontal leg.
  // Monotone horizontal edges retain travel direction; vertical edges only occur inside the leg.
  public static List<XYZ> Avoid(XYZ a,XYZ b,IList<RouteBox> obstacles,double minRun,double maxOffset) {
   if(!obstacles.Any(o=>o.Hits(a,b))) return new List<XYZ>{a,b};
   if(Math.Abs(a.Z-b.Z)>Epsilon) return null; // A vertical leg cannot be cleared by moving it vertically.
   double length=a.DistanceTo(b); var h=(b-a).Normalize();
   var relevant=obstacles.Where(o=>new RouteBox(new XYZ(o.Min.X,o.Min.Y,a.Z-1),new XYZ(o.Max.X,o.Max.Y,a.Z+1)).Hits(a,b)).ToList();
   var xs=new List<double>{0,length}; var zs=new List<double>{a.Z};
   if(maxOffset>=minRun) {zs.Add(a.Z-minRun);zs.Add(a.Z+minRun);zs.Add(a.Z-maxOffset);zs.Add(a.Z+maxOffset);}
   const double gap=0.01; // About 3 mm beyond the already expanded obstacle boundary.
   foreach(var box in relevant) {
    var projections=new[]{new XYZ(box.Min.X,box.Min.Y,a.Z),new XYZ(box.Min.X,box.Max.Y,a.Z),new XYZ(box.Max.X,box.Min.Y,a.Z),new XYZ(box.Max.X,box.Max.Y,a.Z)}.Select(p=>(p-a).DotProduct(h)).ToArray();
    foreach(var x in new[]{projections.Min()-minRun-gap,projections.Max()+minRun+gap}) if(x>=minRun && x<=length-minRun) xs.Add(x);
    foreach(var z in new[]{box.Min.Z-gap,box.Max.Z+gap}) if(Math.Abs(z-a.Z)<=maxOffset && Math.Abs(z-a.Z)>=minRun) zs.Add(z);
   }
   xs=xs.Distinct().OrderBy(x=>x).ToList(); zs=zs.Distinct().OrderBy(z=>z).ToList();
   if(xs.Count*zs.Count>6000) throw new InvalidOperationException("Vùng clash quá phức tạp. Hãy chia tuyến bằng các điểm dẫn đường gần vật cản.");
   int nx=xs.Count,nz=zs.Count,baseZ=zs.IndexOf(a.Z),count=nx*nz*3;
   var distance=Enumerable.Repeat(double.PositiveInfinity,count).ToArray(); var prev=Enumerable.Repeat(-1,count).ToArray();
   // State 0: horizontal; 1: upward; 2: downward. Initial/final state must be horizontal.
   int start=baseZ*3,finish=((nx-1)*nz+baseZ)*3;
   var queue=new SortedSet<Tuple<double,int>>(Comparer<Tuple<double,int>>.Create((x,y)=> {int c=x.Item1.CompareTo(y.Item1);return c!=0?c:x.Item2.CompareTo(y.Item2);}));
   distance[start]=0;queue.Add(Tuple.Create(0.0,start));
   Func<int,int,XYZ> point=(x,z)=>a+h*xs[x]+new XYZ(0,0,zs[z]-a.Z);
   while(queue.Count>0) {
    var item=queue.Min;queue.Remove(item);int id=item.Item2;
    if(item.Item1>distance[id]+Epsilon) continue; if(id==finish) break;
    int state=id%3,node=id/3,ix=node/nz,iz=node%nz;
    var targets=new List<int>();
    for(int x=ix+1;x<nx;x++) if(xs[x]-xs[ix]>=minRun-Epsilon) targets.Add((x*nz+iz)*3);
    if(state==0 && ix>0 && ix<nx-1) for(int z=0;z<nz;z++)
     if(Math.Abs(zs[z]-zs[iz])>=minRun-Epsilon) targets.Add((ix*nz+z)*3+(zs[z]>zs[iz]?1:2));
    var p=point(ix,iz);
    foreach(int next in targets) {
     int n=next/3;var q=point(n/nz,n%nz);
     if(obstacles.Any(o=>o.Hits(p,q))) continue;
     double cost=distance[id]+p.DistanceTo(q);
     if(cost>=distance[next]-Epsilon) continue;
     distance[next]=cost;prev[next]=id;queue.Add(Tuple.Create(cost,next));
    }
   }
   if(double.IsPositiveInfinity(distance[finish])) return null;
   var route=new List<XYZ>(); for(int id=finish;id!=-1;id=prev[id]) {int n=id/3;route.Add(point(n/nz,n%nz));}
   route.Reverse();return Clean(route);
  }
  public static void TerminalFlex(IList<XYZ> route,XYZ waypoint,double roundLength,double minRun,out List<XYZ> rigid,out List<XYZ> flex) {
   var p=Clean(route);int segment=p.Count-2;
   if(segment<0) throw new InvalidOperationException("Tuyến quá ngắn.");
   if(Math.Abs(p[segment+1].Z-p[segment].Z)>Epsilon) segment--;
   if(segment<0 || Math.Abs(p[segment+1].Z-p[segment].Z)>Epsilon) throw new InvalidOperationException("Cần đoạn ngang trước B.");
   var start=p[segment];var end=p[segment+1];var heading=(end-start).Normalize();
   double length=start.DistanceTo(end),cut=length-roundLength-minRun;
   if(waypoint!=null) {
    double along=(waypoint-start).DotProduct(heading);
    bool on=along>=0 && along<=length && (start+heading*along).DistanceTo(waypoint)<Epsilon;
    if(on && along>cut+Epsilon || p.Skip(segment+1).Any(q=>q.DistanceTo(waypoint)<Epsilon))
     throw new InvalidOperationException("Điểm cuối quá gần B để lắp chuyển tròn. Hãy dời điểm dẫn đường về trước.");
   }
   if(cut<minRun) throw new InvalidOperationException("Không đủ chiều dài lắp chuyển tròn và flex.");
   var splice=start+heading*cut;
   rigid=p.Take(segment+1).ToList();rigid.Add(splice);
   flex=new List<XYZ>{splice+heading*roundLength};flex.AddRange(p.Skip(segment+1));
  }
  // Split the final requested centerline length into flex; never leave a tiny rigid segment.
  public static void SplitFlex(IList<XYZ> route,double flexLength,double minRun,out List<XYZ> rigid,out List<XYZ> flex) {
   double total=Length(route),cut=total-flexLength;
   if(cut<minRun) {rigid=new List<XYZ>{route[0]};flex=new List<XYZ>(route);return;}
   rigid=new List<XYZ>{route[0]};double walked=0;flex=null;
   for(int i=1;i<route.Count;i++) {
    double length=route[i].DistanceTo(route[i-1]);
    if(walked+length>=cut-Epsilon) {
     double distance=cut-walked;
     if(distance<minRun) distance=0;
     if(length-distance<minRun) distance=length;
     var split=route[i-1]+(route[i]-route[i-1]).Normalize()*distance;
     if(split.DistanceTo(rigid.Last())>Epsilon) rigid.Add(split);
     flex=new List<XYZ>{split};flex.AddRange(route.Skip(i).Where(p=>p.DistanceTo(split)>Epsilon));
     if(flex.Count<2) throw new InvalidOperationException("Đoạn flex quá ngắn; hãy tăng chiều dài flex.");
     return;
    }
    rigid.Add(route[i]);walked+=length;
   }
   throw new InvalidOperationException("Không chia được đoạn flex.");
  }
 }
}



