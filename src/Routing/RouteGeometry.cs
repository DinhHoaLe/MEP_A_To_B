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
  public RouteBox Expanded(double horizontalMargin,double verticalMargin) {
   var v=new XYZ(horizontalMargin,horizontalMargin,verticalMargin); return new RouteBox(Min-v,Max+v,Label);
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
   public const double DropStep=100/304.8;
  public static bool PreservesDirection(XYZ before,XYZ after,double minLength) {
   if(before.DistanceTo(new XYZ(0,0,0))<Epsilon || after.DistanceTo(new XYZ(0,0,0))<=minLength) return false;
   return before.Normalize().DotProduct(after.Normalize())>1-1e-6;
  }
  public static List<XYZ> FlexFromPickedPoint(IList<XYZ> rigid,XYZ picked,XYZ terminal) {
   if(rigid.Count==0 || rigid.Last().DistanceTo(picked)>Epsilon) throw new InvalidOperationException("Duct cứng phải kết thúc tại điểm bắt đầu Flex đã chọn.");
   if(picked.DistanceTo(terminal)<Epsilon) throw new InvalidOperationException("Điểm bắt đầu Flex trùng connector miệng gió. Hãy chọn mép miệng gió phía duct đi tới.");
   return new List<XYZ>{picked,terminal};
  }
  static double CrossXY(XYZ a,XYZ b) {return a.X*b.Y-a.Y*b.X;}
  public static List<XYZ> FootprintHull(IEnumerable<XYZ> vertices) {
   var points=vertices.Select(p=>new XYZ(p.X,p.Y,0)).OrderBy(p=>p.X).ThenBy(p=>p.Y).ToList();
   var unique=new List<XYZ>();foreach(var p in points) if(unique.Count==0 || p.DistanceTo(unique.Last())>Epsilon) unique.Add(p);
   if(unique.Count<3) return unique;
   var lower=new List<XYZ>();var upper=new List<XYZ>();
   foreach(var p in unique) {while(lower.Count>=2 && CrossXY(lower.Last()-lower[lower.Count-2],p-lower.Last())<=Epsilon) lower.RemoveAt(lower.Count-1);lower.Add(p);}
   for(int i=unique.Count-1;i>=0;i--) {var p=unique[i];while(upper.Count>=2 && CrossXY(upper.Last()-upper[upper.Count-2],p-upper.Last())<=Epsilon) upper.RemoveAt(upper.Count-1);upper.Add(p);}
   lower.RemoveAt(lower.Count-1);upper.RemoveAt(upper.Count-1);lower.AddRange(upper);return lower;
  }
  public static List<XYZ> StopAtTerminalEdge(IList<XYZ> route,IList<XYZ> hull) {
   if(route.Count<2 || hull.Count<3) throw new InvalidOperationException("Không đủ hình học để tìm mép miệng gió.");
   var result=new List<XYZ>{route[0]};
   for(int i=1;i<route.Count;i++) {
    var start=route[i-1];var delta=route[i]-start;double enter=0,leave=1;bool hit=true;
    for(int j=0;j<hull.Count;j++) {
     var edge=hull[(j+1)%hull.Count]-hull[j];
     double offset=CrossXY(edge,start-hull[j]),slope=CrossXY(edge,delta);
     if(Math.Abs(slope)<1e-12) {if(offset<-Epsilon) {hit=false;break;}continue;}
     double t=-offset/slope;if(slope>0) enter=Math.Max(enter,t);else leave=Math.Min(leave,t);
     if(enter>leave+1e-10) {hit=false;break;}
    }
    if(hit && enter<=1 && leave>=0) {
     var boundary=start+delta*Math.Max(0,enter);
     if(i==1 && boundary.DistanceTo(route[0])<Epsilon) throw new InvalidOperationException("Điểm dẫn đường cuối nằm trong hoặc ngay mép miệng gió. Hãy đặt điểm dẫn đường bên ngoài để xác định hướng duct đi tới.");
     if(boundary.DistanceTo(result.Last())>Epsilon) result.Add(boundary);
     return Clean(result);
    }
    result.Add(route[i]);
   }
   throw new InvalidOperationException("Tuyến không đi vào hình chiếu miệng gió; không xác định được mép bắt đầu Flex.");
  }
  static readonly double[] Angles={90,45,60,30,15,75,10,20,40,50,70,80};
  public static double Length(IList<XYZ> p) {
   double sum=0; for(int i=1;i<p.Count;i++) sum+=p[i].DistanceTo(p[i-1]); return sum;
  }
  public static bool LevelOrVertical(XYZ v) { return Math.Abs(v.Z)<Epsilon || Math.Sqrt(v.X*v.X+v.Y*v.Y)<Epsilon; }
  public static bool IsOrthogonalOr45(XYZ v) {
   double horizontal=Math.Sqrt(v.X*v.X+v.Y*v.Y);
   if(horizontal<Epsilon || Math.Abs(v.Z)<Epsilon) return true;
   return Math.Abs(Math.Abs(v.Z)-horizontal)<1e-6*Math.Max(1,Math.Max(horizontal,Math.Abs(v.Z)));
  }
  static bool IsStraightOnRouteAxes(XYZ v,XYZ routeAxis) {
   double horizontal=Math.Sqrt(v.X*v.X+v.Y*v.Y);
   if(horizontal<Epsilon) return true; // vertical connector approach
   var axis=HorizontalAxis(routeAxis);
   var direction=new XYZ(v.X/horizontal,v.Y/horizontal,0);
   return Math.Abs(direction.DotProduct(axis))>1-1e-6
    || Math.Abs(direction.DotProduct(new XYZ(-axis.Y,axis.X,0)))>1-1e-6;
  }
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
     if(d.DistanceTo(new XYZ(0,0,0))<minRun-Epsilon || !IsOrthogonalOr45(d)) return false;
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
  // Stay on the requested elevation envelope first, then preferred bend classes,
  // then shortest length. A shorter diagonal never outranks feasible right angles.
  public static int Compare(IList<XYZ> a,IList<XYZ> b,XYZ initial) {
   int plane=HasElevationDetour(a).CompareTo(HasElevationDetour(b));if(plane!=0) return plane;
   double delta=Length(a)-Length(b);
   var aa=AngleCounts(a,initial); var bb=AngleCounts(b,initial);
   for(int i=aa.Length-1;i>0;i--) if(aa[i]!=bb[i]) return aa[i].CompareTo(bb[i]);
   if(Math.Abs(delta)>Epsilon) return delta<0?-1:1; return a.Count.CompareTo(b.Count);
  }
  static bool HasElevationDetour(IList<XYZ> points) {
   double travel=0;for(int i=1;i<points.Count;i++) travel+=Math.Abs(points[i].Z-points[i-1].Z);
   return travel>Math.Abs(points.Last().Z-points[0].Z)+Epsilon;
  }
  public static bool ContainsOrigin2D(XYZ a,XYZ b,XYZ c) {
   double area=(b.X-a.X)*(c.Y-a.Y)-(b.Y-a.Y)*(c.X-a.X);
   if(Math.Abs(area)<1e-10) return false;
   double ab=a.X*b.Y-a.Y*b.X,bc=b.X*c.Y-b.Y*c.X,ca=c.X*a.Y-c.Y*a.X;
   return (ab>=-1e-10 && bc>=-1e-10 && ca>=-1e-10) || (ab<=1e-10 && bc<=1e-10 && ca<=1e-10);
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
   return PlanAligned(start,direction,needsLead,end,targetDirection,lead,obstacles,maxOffset,direction);
  }
  public static XYZ HorizontalAxis(XYZ direction) {
   var axis=new XYZ(direction.X,direction.Y,0);
   return axis.DistanceTo(new XYZ(0,0,0))<Epsilon?new XYZ(1,0,0):axis.Normalize();
  }
  public static bool IsOrthogonal(IList<XYZ> points,XYZ axis) {
   var along=HorizontalAxis(axis);var across=new XYZ(-along.Y,along.X,0);
   for(int i=1;i<points.Count;i++) {
    var delta=points[i]-points[i-1];
    if(Math.Sqrt(delta.X*delta.X+delta.Y*delta.Y)<Epsilon) continue;
    if(Math.Abs(delta.Z)>Epsilon) return false;
    var h=delta.Normalize();
    if(Math.Abs(h.DotProduct(along))<1-1e-8 && Math.Abs(h.DotProduct(across))<1-1e-8) return false;
   }
   return true;
  }
  // Doglegs provide space for elbows when a two-leg L route is too short,
  // points lie behind the incoming heading, or the destination faces sideways.
  static IEnumerable<List<XYZ>> OrthogonalCandidates(XYZ start,XYZ direction,bool needsLead,XYZ end,XYZ targetDirection,double lead,XYZ axis) {
   var x=HorizontalAxis(axis);var y=new XYZ(-x.Y,x.X,0);
   foreach(double factor in new[]{0.5,1.0,2.0,3.0}) {
    var exit=needsLead?start+direction*lead*factor:start;
    var entry=targetDirection==null?end:end+targetDirection*lead*factor;
    var delta=entry-exit;double dx=delta.DotProduct(x),dy=delta.DotProduct(y);
    var above=new XYZ(entry.X,entry.Y,exit.Z);
    Func<double,double,XYZ> point=(u,v)=>exit+x*u+y*v;
    yield return Clean(new[]{start,exit,point(dx,0),above,entry,end});
    yield return Clean(new[]{start,exit,point(0,dy),above,entry,end});
    var xs=new[]{0.0,dx,-lead,lead,dx-lead,dx+lead,-2*lead,2*lead,dx-2*lead,dx+2*lead};
    var ys=new[]{0.0,dy,-lead,lead,dy-lead,dy+lead,-2*lead,2*lead,dy-2*lead,dy+2*lead};
    foreach(double u in xs) yield return Clean(new[]{start,exit,point(u,0),point(u,dy),above,entry,end});
    foreach(double v in ys) yield return Clean(new[]{start,exit,point(0,v),point(dx,v),above,entry,end});
    foreach(double u in xs) foreach(double v in ys) {
     yield return Clean(new[]{start,exit,point(u,0),point(u,v),point(dx,v),above,entry,end});
     yield return Clean(new[]{start,exit,point(0,v),point(u,v),point(u,dy),above,entry,end});
    }
   }
  }
  public static List<XYZ> PlanAligned(XYZ start,XYZ direction,bool needsLead,XYZ end,XYZ targetDirection,
    double lead,IList<RouteBox> obstacles,double maxOffset,XYZ routeAxis) {
   if(targetDirection!=null && !LevelOrVertical(targetDirection)) throw new InvalidOperationException("Connector B bị nghiêng; ống cứng cần đầu nằm ngang hoặc đứng.");
   // Picked points are route corners: preserve the requested XY line exactly.
   // Clash recovery may only change Z and must return to this same line.
   var horizontalEnd=new XYZ(end.X,end.Y,start.Z);
   bool splitVertical=Math.Abs(end.Z-start.Z)>Epsilon && targetDirection!=null && Math.Sqrt((end.X-start.X)*(end.X-start.X)+(end.Y-start.Y)*(end.Y-start.Y))>Epsilon;
   if(Math.Abs(end.Z-start.Z)>Epsilon && !splitVertical)
    throw new InvalidOperationException("Các điểm dẫn đường cần cùng cao độ; chỉ đầu connector cuối tuyến mới tự nối đứng theo Z.");
   var requested=splitVertical?Clean(new[]{start,horizontalEnd,end}):Clean(new[]{start,end});
   // Resolve any diagonal plan delta into two straight, 90-degree runs in the
   // source duct's local axes. This keeps every picked waypoint exact while
   // preventing Revit from creating a slanted rigid duct between picks.
   var direct=new List<XYZ>{requested[0]};
   var axis=HorizontalAxis(routeAxis);var across=new XYZ(-axis.Y,axis.X,0);
   for(int i=1;i<requested.Count;i++) {
    var from=direct.Last();var to=requested[i];var delta=to-from;
    if(Math.Sqrt(delta.X*delta.X+delta.Y*delta.Y)>Epsilon && Math.Abs(delta.Z)<Epsilon) {
     double along=delta.DotProduct(axis),side=delta.DotProduct(across);
     var corner=from+axis*along;
     if(corner.DistanceTo(from)>Epsilon && corner.DistanceTo(to)>Epsilon) direct.Add(corner);
    }
    direct.Add(to);
   }
   if(direct.Count<2) return direct;
   if(splitVertical && !LevelOrVertical(targetDirection)) throw new InvalidOperationException("Đầu connector cuối cần nằm ngang hoặc đứng.");
   var route=new List<XYZ>{direct[0]};
   for(int i=1;i<direct.Count;i++) {
    var legStart=direct[i-1];var legEnd=direct[i];
    List<XYZ> segment=new List<XYZ>{legStart,legEnd};
    if(obstacles.Any(o=>o.Hits(legStart,legEnd))) {
     if(Math.Abs(legEnd.Z-legStart.Z)>Epsilon) throw new InvalidOperationException("Đoạn đứng vào connector bị clash; không thể hạ/nâng theo Z trên đoạn này.");
     segment=Avoid(legStart,legEnd,obstacles,lead/2,maxOffset);
     if(segment==null) throw new InvalidOperationException("Không thể né clash bằng hạ/nâng Z giữa hai điểm pick. Điểm pick được giữ nguyên; thử đổi điểm hoặc tăng giới hạn nâng/hạ.");
    }
    route.AddRange(segment.Skip(1));
   }
   if(!Valid(route,direction,null,Math.Min(lead/2,route.Where((p,i)=>i>0).Select((p,i)=>p.DistanceTo(route[i])).DefaultIfEmpty(lead/2).Min())))
    throw new InvalidOperationException("Đoạn giữa hai điểm pick quá ngắn cho fitting.");
   return route;
  }
  static int CompareAligned(IList<XYZ> a,IList<XYZ> b,XYZ direction,XYZ axis) {
   bool aa=IsOrthogonal(a,axis),bb=IsOrthogonal(b,axis);
   if(aa!=bb) return aa?-1:1;
   return Compare(a,b,direction);
  }
  public static List<XYZ> Avoid(XYZ a,XYZ b,IList<RouteBox> obstacles,double minRun,double maxOffset) {
    if(Math.Abs(a.Z-b.Z)>Epsilon) return null;
    if(!obstacles.Any(o=>o.Hits(a,b))) return new List<XYZ>{a,b};
    double length=a.DistanceTo(b),horizontal=Math.Sqrt((b.X-a.X)*(b.X-a.X)+(b.Y-a.Y)*(b.Y-a.Y));
    if(horizontal<Epsilon || maxOffset<minRun-Epsilon) return null;
    var h=new XYZ((b.X-a.X)/horizontal,(b.Y-a.Y)/horizontal,0);
    var interval=ClashInterval(a,b,h,obstacles);
    if(interval==null) return new List<XYZ>{a,b};
    var relevant=obstacles.Where(o=>o.Hits(a,b)).ToList();
    const double gap=0.01;
    double firstDrop=Math.Ceiling(Math.Max(minRun,a.Z-relevant.Min(o=>o.Min.Z)+gap)/DropStep-Epsilon)*DropStep;
    if(firstDrop>maxOffset+Epsilon) return null;
    // Flow: probe 45-degree ramps downward in 100 mm increments. Keep lowering
    // only while that route still clashes. At the first clear elevation, test
    // a 90-degree elbow route at that exact elevation, then stop either way.
    for(double drop=firstDrop;drop<=maxOffset+Epsilon;drop+=DropStep) {
     double actual=Math.Min(drop,maxOffset);
     var ramp=BuildDropRoute(a,b,h,interval.Item1,interval.Item2,actual,minRun,false,-1);
     if(ramp==null || obstacles.Any(o=>RouteHits(o,ramp))) {
      if(actual>=maxOffset-Epsilon) break;
      continue;
     }
     var vertical=BuildDropRoute(a,b,h,interval.Item1,interval.Item2,actual,minRun,true,-1);
     if(vertical!=null && !obstacles.Any(o=>RouteHits(o,vertical))) return vertical;
     return ramp;
    }
    // No clearance within the configured elevation offset.
    return null;
  }
   static Tuple<double,double> ClashInterval(XYZ a,XYZ b,XYZ h,IList<RouteBox> obstacles) {
    double length=a.DistanceTo(b),min=length,max=0;bool found=false;
    foreach(var box in obstacles.Where(o=>o.Hits(a,b))) {
     var values=new List<double>();
     foreach(double x in new[]{box.Min.X,box.Max.X}) foreach(double y in new[]{box.Min.Y,box.Max.Y})
      values.Add((new XYZ(x,y,a.Z)-a).DotProduct(h));
     double lo=Math.Max(0,values.Min()),hi=Math.Min(length,values.Max());
     if(lo<=hi+Epsilon) {min=Math.Min(min,lo);max=Math.Max(max,hi);found=true;}
    }
    return found?Tuple.Create(min,max):null;
   }
   static List<XYZ> BuildDropRoute(XYZ a,XYZ b,XYZ h,double start,double end,double drop,double minRun,bool rightAngle,double sign=-1) {
    if(drop<minRun-Epsilon || end-start<minRun-Epsilon) return null;
    double diagonalRun=rightAngle?0:drop;
    const double clearance=0.02;
    double first=rightAngle?start-clearance:start-diagonalRun,last=rightAngle?end+clearance:end+diagonalRun,length=a.DistanceTo(b);
    if(first<minRun-Epsilon || length-last<minRun-Epsilon) return null;
    var vertical=new XYZ(0,0,sign*drop);
    double dropAt=rightAngle?first:start, riseAt=rightAngle?last:end;
    XYZ highStart=a+h*first,lowStart=a+h*dropAt+vertical;
    XYZ lowEnd=a+h*riseAt+vertical,highEnd=a+h*last;
    List<XYZ> route=new List<XYZ>{a,highStart,lowStart,lowEnd,highEnd,b};
    return Clean(route);
   }
   static bool RouteHits(RouteBox box,IList<XYZ> route) {
    for(int i=1;i<route.Count;i++) if(box.Hits(route[i-1],route[i])) return true;
    return false;
   }
  public static void TerminalFlex(IList<XYZ> route,XYZ waypoint,double approachLength,double minRun,out List<XYZ> rigid,out List<XYZ> flex) {
   var p=Clean(route);int segment=p.Count-2;
   if(segment<0) throw new InvalidOperationException("Tuyến quá ngắn.");
   if(Math.Abs(p[segment+1].Z-p[segment].Z)>Epsilon) segment--;
   if(segment<0 || Math.Abs(p[segment+1].Z-p[segment].Z)>Epsilon) throw new InvalidOperationException("Cần đoạn ngang trước B.");
   var start=p[segment];var end=p[segment+1];var heading=(end-start).Normalize();
   double length=start.DistanceTo(end),cut=length-approachLength-minRun;
   if(waypoint!=null) {
    double along=(waypoint-start).DotProduct(heading);
    bool on=along>=0 && along<=length && (start+heading*along).DistanceTo(waypoint)<Epsilon;
    if(on && along>cut+Epsilon || p.Skip(segment+1).Any(q=>q.DistanceTo(waypoint)<Epsilon))
     throw new InvalidOperationException("Điểm cuối quá gần B để chừa chiều dài uốn flex. Hãy dời điểm dẫn đường về trước.");
   }
   if(cut<minRun) throw new InvalidOperationException("Không đủ chiều dài ống cứng và phần uốn flex trước miệng gió.");
   var splice=start+heading*cut;
   rigid=p.Take(segment+1).ToList();rigid.Add(splice);
   // The flex begins exactly where rigid ends. Join creates a transition only
   // for differing profiles; no extra rigid duct is reserved or created here.
   flex=new List<XYZ>{splice};flex.AddRange(p.Skip(segment+1));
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



