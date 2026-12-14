$ErrorActionPreference = 'Stop'
$source = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'DuctRouteCommand.cs') -Raw
$start = $source.IndexOf('  static List<XYZ> Plan(')
$end = $source.IndexOf('  static double Size(', $start)
$planner = $source.Substring($start, $end - $start).Replace('static List<XYZ> Plan(', 'public static List<XYZ> Plan(')
# Pure mathematical stand-ins: tests route planning, not Revit fitting creation.
$support = @'
using System;
using System.Collections.Generic;
public class XYZ {
 public double X,Y,Z;
 public XYZ(double x,double y,double z) { X=x;Y=y;Z=z; }
 public static XYZ operator +(XYZ a,XYZ b) { return new XYZ(a.X+b.X,a.Y+b.Y,a.Z+b.Z); }
 public static XYZ operator -(XYZ a,XYZ b) { return new XYZ(a.X-b.X,a.Y-b.Y,a.Z-b.Z); }
 public static XYZ operator -(XYZ a) { return a*(-1); }
 public static XYZ operator *(XYZ a,double t) { return new XYZ(a.X*t,a.Y*t,a.Z*t); }
 public double DotProduct(XYZ b) { return X*b.X+Y*b.Y+Z*b.Z; }
 public XYZ Normalize() { return this*(1/Math.Sqrt(DotProduct(this))); }
 public double DistanceTo(XYZ b) { var d=this-b; return Math.Sqrt(d.DotProduct(d)); }
 public double AngleTo(XYZ b) { return Math.Acos(Math.Max(-1,Math.Min(1,Normalize().DotProduct(b.Normalize())))); }
}
public class Frame { public XYZ BasisX,BasisY,BasisZ; }
public class Duct {}
public class Connector { public XYZ Origin; public Frame CoordinateSystem; public object Owner; }
public class GeometryTests {
 static XYZ Direction(Connector c) { return c.CoordinateSystem.BasisZ.Normalize(); }
 public static void Run() {
  int count=0;
  foreach(double yaw in new[]{0.0,0.3,0.8,1.5,2.8}) foreach(double pitch in new[]{0.0,0.5,1.2}) {
   var z=new XYZ(Math.Cos(yaw)*Math.Cos(pitch),Math.Sin(yaw)*Math.Cos(pitch),Math.Sin(pitch));
   var x=new XYZ(-Math.Sin(yaw),Math.Cos(yaw),0);
   var y=new XYZ(-Math.Cos(yaw)*Math.Sin(pitch),-Math.Sin(yaw)*Math.Sin(pitch),Math.Cos(pitch));
   var a=new Connector { Owner=new Duct(), Origin=new XYZ(0,0,0),CoordinateSystem=new Frame{BasisX=x,BasisY=y,BasisZ=z} };
   var horizontal=new XYZ(Math.Cos(yaw),Math.Sin(yaw),0);
   foreach(double angle in new[]{0.0,0.4,0.9}) {
    var b=new Connector { Origin=horizontal*20+x*10+new XYZ(0,0,-8),CoordinateSystem=new Frame{BasisX=x,BasisY=y,BasisZ=-(horizontal*Math.Cos(angle)+x*Math.Sin(angle))} };
    var route=Plan(a,b,b.Origin,2);
    if(route[0].DistanceTo(a.Origin)>1e-8 || route[route.Count-1].DistanceTo(b.Origin)>1e-8) throw new Exception("Endpoint mismatch");
    if(Math.Abs(route[1].Z-a.Origin.Z)>1e-8) throw new Exception("Must run horizontally first");
    VerifyNoSlope(route);
    if((route[route.Count-1]-route[route.Count-2]).Normalize().DotProduct(-Direction(b))<.999999) throw new Exception("End direction mismatch");
    count++;
   }
   var straight=Plan(a,null,horizontal*20,2);
   if(straight.Count!=2) throw new Exception("Straight route should have one segment");
   count++;
   var diffuser=new Connector { Origin=horizontal*20+x*10+new XYZ(0,0,-8),CoordinateSystem=new Frame{BasisZ=new XYZ(0,0,1)} };
   var drop=Plan(a,diffuser,diffuser.Origin,2);
   VerifyNoSlope(drop);
   if(Math.Abs(drop[1].Z-a.Origin.Z)>1e-8 || Math.Abs(drop[drop.Count-2].Z-a.Origin.Z)>1e-8) throw new Exception("Expected horizontal routing then final vertical drop");
   count++;
   var pickedPoint=Plan(a,null,diffuser.Origin,2);
   VerifyNoSlope(pickedPoint);
   if(Math.Abs(pickedPoint[pickedPoint.Count-2].Z-a.Origin.Z)>1e-8) throw new Exception("Point target must route horizontal then vertical");
   count++;
  }
  var source=new Connector { Owner=new Duct(),Origin=new XYZ(0,0,0),CoordinateSystem=new Frame{BasisZ=new XYZ(1,0,0)} };
  var ninety=Plan(source,null,new XYZ(0,20,-10),2);
  if(ninety.Count!=3 || ninety[1].DistanceTo(new XYZ(0,20,0))>1e-8) throw new Exception("90-degree connection must start at source, without extra duct");
  VerifyNoSlope(ninety); count++;
  bool rejected=false;
  try { var tilted=new Connector { Origin=new XYZ(20,10,-8),CoordinateSystem=new Frame{BasisZ=new XYZ(1,0,1).Normalize()} }; Plan(source,tilted,tilted.Origin,2); }
  catch(InvalidOperationException) { rejected=true; }
  if(!rejected) throw new Exception("Tilted target must not silently create slope");
  count++;
  // A shorter diagonal must lose to a feasible right-angle route, even at large scale.
  foreach(double scale in new[]{1.0,1000.0}) foreach(double yaw in new[]{0.0,0.37,1.2}) {
   var heading=RotateXY(new XYZ(1,0,0),yaw*180/Math.PI);
   var across=new XYZ(-heading.Y,heading.X,0);
   var a=new Connector {Owner=new Duct(),Origin=new XYZ(0,0,0),CoordinateSystem=new Frame{BasisZ=heading}};
   var rightAngle=Plan(a,null,(heading*20+across*10)*scale+new XYZ(0,0,-8),2);
   var counts=PlanarAngleCounts(rightAngle,heading);
   for(int i=1;i<counts.Length;i++) if(counts[i]!=0) throw new Exception("Right angles must beat shorter diagonal");
   VerifyNoSlope(rightAngle); count++;
  }
  var end45=new Connector {Origin=new XYZ(20,10,0),CoordinateSystem=new Frame{BasisZ=-RotateXY(new XYZ(1,0,0),45)}};
  var fortyFive=Plan(source,end45,end45.Origin,2);
  var ranks=PlanarAngleCounts(fortyFive,Direction(source));
  if(ranks[1]==0) throw new Exception("45-degree fallback expected for 45-degree destination");
  for(int i=2;i<ranks.Length;i++) if(ranks[i]!=0) throw new Exception("Standard 45-degree path must beat lower priorities");
  count++;
  for(int i=0;i<PreferredAngles.Length;i++) {
   var better=new int[PreferredAngles.Length+1]; var worse=new int[better.Length];
   better[i]=5; worse[i+1]=1;
   if(CompareAngles(better,worse)>=0) throw new Exception("Angle priority order violated");
   count++;
  }
  var endOdd=new Connector {Origin=new XYZ(20,10,0),CoordinateSystem=new Frame{BasisZ=-RotateXY(new XYZ(1,0,0),37)}};
  var odd=Plan(source,endOdd,endOdd.Origin,2);
  VerifyNoSlope(odd);
  if(PlanarAngleCounts(odd,Direction(source))[PreferredAngles.Length]==0) throw new Exception("37-degree destination requires irregular fallback in this plane");
  count++;
  Console.WriteLine("PASS: "+count+" no-slope, no-stub, rotation, 90-degree priority, standard-angle and irregular fallback cases.");
 }
 static void VerifyNoSlope(List<XYZ> route) {
  for(int i=1;i<route.Count;i++) {
   var d=route[i]-route[i-1];
   if(Math.Abs(d.Z)>1e-8 && Math.Sqrt(d.X*d.X+d.Y*d.Y)>1e-8) throw new Exception("Sloped segment detected");
  }
 }
'@
Add-Type -TypeDefinition ($support + $planner + "`n}")
[GeometryTests]::Run()
