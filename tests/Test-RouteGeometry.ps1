$ErrorActionPreference = 'Stop'
$planner = Get-Content -LiteralPath (Join-Path $PSScriptRoot '../src/Routing/RouteGeometry.cs') -Raw
# Test the production planner with a mathematical XYZ stand-in; no Revit process required.
$support = @'
using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
namespace Autodesk.Revit.DB {
 public class XYZ {
  public double X,Y,Z;
  public XYZ(double x,double y,double z) {X=x;Y=y;Z=z;}
  public static XYZ operator +(XYZ a,XYZ b) {return new XYZ(a.X+b.X,a.Y+b.Y,a.Z+b.Z);}
  public static XYZ operator -(XYZ a,XYZ b) {return new XYZ(a.X-b.X,a.Y-b.Y,a.Z-b.Z);}
  public static XYZ operator -(XYZ a) {return a*(-1);}
  public static XYZ operator *(XYZ a,double t) {return new XYZ(a.X*t,a.Y*t,a.Z*t);}
  public double DotProduct(XYZ b) {return X*b.X+Y*b.Y+Z*b.Z;}
  public XYZ Normalize() {double length=Math.Sqrt(DotProduct(this));if(length<1e-12) throw new Exception("Zero direction");return this*(1/length);}
  public double DistanceTo(XYZ b) {var d=this-b;return Math.Sqrt(d.DotProduct(d));}
  public double AngleTo(XYZ b) {return Math.Acos(Math.Max(-1,Math.Min(1,Normalize().DotProduct(b.Normalize()))));}
 }
}
namespace MEP_A_to_B {
 public static class GeometryTests {
  static int count;
  static readonly XYZ Zero=new XYZ(0,0,0), East=new XYZ(1,0,0);
  static readonly List<RouteBox> Empty=new List<RouteBox>();
  static void Check(bool value,string message) {if(!value) throw new Exception(message);count++;}
  static void Near(double a,double b,string message) {Check(Math.Abs(a-b)<1e-5,message+": "+a+" != "+b);}
  static void Clear(IList<XYZ> route,IList<RouteBox> boxes) {
   Check(route!=null,"Expected a route");
   for(int i=1;i<route.Count;i++) {
    Check(RouteGeometry.LevelOrVertical(route[i]-route[i-1]),"Sloped rigid segment");
    Check(!boxes.Any(box=>box.Hits(route[i-1],route[i])),"Route hits obstacle");
   }
  }
  public static void Run() {
   foreach(double yaw in new[]{0.0,0.37,1.2,2.8}) foreach(double scale in new[]{1.0,1000.0}) {
    var h=new XYZ(Math.Cos(yaw),Math.Sin(yaw),0);var across=new XYZ(-h.Y,h.X,0);
    var end=(h*20+across*10)*scale+new XYZ(0,0,-8);
    var route=RouteGeometry.Plan(Zero,h,false,end,null,2,Empty,5);
    Near(RouteGeometry.Length(route),30*scale+8,"90-degree route wins");
    Near(route[route.Count-2].Z,0,"Height change must be at destination");Clear(route,Empty);
    var straight=RouteGeometry.Plan(Zero,h,false,h*20,null,2,Empty,5);
    Check(straight.Count==2,"Straight source continuation must stay one segment");
    var targetDir=new XYZ(0,0,1);
    var drop=RouteGeometry.Plan(Zero,h,false,end,targetDir,2,Empty,5);
    Near(drop[drop.Count-2].Z,0,"Diffuser drop must be last");Clear(drop,Empty);
    Check(RouteGeometry.Valid(drop,h,-targetDir,1),"Destination approach direction");
   }
   var right=new List<XYZ>{Zero,new XYZ(10,0,0),new XYZ(10,10,0)};
   var diagonal=new List<XYZ>{Zero,new XYZ(10,10,0)};
   Check(RouteGeometry.Compare(diagonal,right,East)>0,"Length must outrank angle classes");
   double offset=(20-10*Math.Sqrt(2))/2;
   var equalOdd=new List<XYZ>{Zero,new XYZ(offset,-offset,0),new XYZ(10,10-2*offset,0),new XYZ(10,10,0)};
   var equal90=new List<XYZ>{Zero,new XYZ(10,0,0),new XYZ(10,10,0)};
   Check(RouteGeometry.Valid(equalOdd,East,null,1) && RouteGeometry.Valid(equal90,East,null,1),"Equal-length alternatives must both be feasible");
   Near(RouteGeometry.Length(equalOdd),RouteGeometry.Length(equal90),"Tie fixture");
   Check(RouteGeometry.Compare(equal90,equalOdd,East)<0,"90 degrees breaks equal-length ties");
   var ninety=RouteGeometry.Plan(Zero,East,false,new XYZ(0,20,-10),null,2,Empty,5);
   Check(ninety.Count==3,"No unnecessary straight stub at A");
   bool rejected=false;try {RouteGeometry.Plan(Zero,East,false,new XYZ(20,10,-8),new XYZ(1,0,1).Normalize(),2,Empty,5);}catch(InvalidOperationException) {rejected=true;}
   Check(rejected,"Tilted rigid destination rejected");
   foreach(double angle in new[]{0.0,45.0,37.0}) {
    var dir=-new XYZ(Math.Cos(angle*Math.PI/180),Math.Sin(angle*Math.PI/180),0);
    var route=RouteGeometry.Plan(Zero,East,false,new XYZ(20,10,-8),dir,2,Empty,5);
    Check(RouteGeometry.Valid(route,East,-dir,1),"Rotated target connector");Clear(route,Empty);
   }
   var beam=new RouteBox(new XYZ(8,-2,-1),new XYZ(12,2,2),"beam");
   var boxes=new List<RouteBox>{beam};
   var detour=RouteGeometry.Avoid(Zero,new XYZ(20,0,0),boxes,1,5);
   Clear(detour,boxes);Near(RouteGeometry.Length(detour),22.02,"Choose shorter downward detour");
   Check(detour.Any(p=>p.Z<0),"Downward path expected");
   Check(detour[1].Z==0 && detour[detour.Count-2].Z==0,"Keep horizontal approach at both ends");
   boxes.Add(new RouteBox(new XYZ(0,-3,-3),new XYZ(20,3,-0.5),"floor"));
   detour=RouteGeometry.Avoid(Zero,new XYZ(20,0,0),boxes,1,5);
   Clear(detour,boxes);Near(RouteGeometry.Length(detour),24.02,"Floor forces upward detour");
   boxes.Add(new RouteBox(new XYZ(0,-3,0.5),new XYZ(20,3,5),"ceiling"));
   Check(RouteGeometry.Avoid(Zero,new XYZ(20,0,0),boxes,1,5)==null,"No clearance above or below must fail");
   Check(RouteGeometry.Avoid(Zero,new XYZ(20,0,0),new List<RouteBox>{beam},1,0.5)==null,"Respect offset limit");
   Check(RouteGeometry.Avoid(new XYZ(10,0,-5),new XYZ(10,0,5),new List<RouteBox>{beam},1,10)==null,"Cannot clear a vertical clash by vertical translation");
   var two=new List<RouteBox>{beam,new RouteBox(new XYZ(13,-2,-2),new XYZ(16,2,1))};
   Clear(RouteGeometry.Avoid(Zero,new XYZ(25,0,0),two,1,5),two);
   var expanded=beam.Expanded(1);
   Check(!beam.Hits(new XYZ(0,2.5,0),new XYZ(20,2.5,0)) && expanded.Hits(new XYZ(0,2.5,0),new XYZ(20,2.5,0)),"Duct radius and clearance must expand obstacles");
   // Full planner must retain the clear shortest route while applying elevation detours.
   var wideBeam=new RouteBox(new XYZ(8,-100,-1),new XYZ(12,100,2));
   var blockedPlan=RouteGeometry.Plan(Zero,East,false,new XYZ(20,0,0),null,2,new List<RouteBox>{wideBeam},5);
   Clear(blockedPlan,new List<RouteBox>{wideBeam});Near(RouteGeometry.Length(blockedPlan),22.02,"Shortest elevation bypass");
   var thin=new List<RouteBox>{new RouteBox(new XYZ(8,-2,-0.1),new XYZ(12,2,0.1))};
   Clear(RouteGeometry.Avoid(Zero,new XYZ(20,0,0),thin,1,5),thin);
   var waypoints=new[]{new XYZ(10,5,0),new XYZ(20,10,0),new XYZ(25,15,-8)};
   var chain=new List<XYZ>{Zero};var heading=East;
   foreach(var point in waypoints) {
    var leg=RouteGeometry.Plan(chain.Last(),heading,false,point,null,2,Empty,5);
    chain.AddRange(leg.Skip(1));heading=(chain.Last()-chain[chain.Count-2]).Normalize();
    Near(chain.Last().DistanceTo(point),0,"Visit each waypoint in order");
   }
   Check(RouteGeometry.Valid(RouteGeometry.Clean(chain),East,null,1),"Waypoint joins remain valid");
   List<XYZ> rigid,flex;
   var flexRoute=new List<XYZ>{Zero,new XYZ(20,0,0),new XYZ(20,0,-8)};
   RouteGeometry.SplitFlex(flexRoute,10,1,out rigid,out flex);
   Near(RouteGeometry.Length(flex),10,"Requested flex centerline length");
   Near(rigid.Last().DistanceTo(flex[0]),0,"Rigid/flex splice coincides");
   Near(flex.Last().DistanceTo(flexRoute.Last()),0,"Flex reaches B");
   RouteGeometry.SplitFlex(flexRoute,7.5,1,out rigid,out flex);
   Check(rigid.Last().DistanceTo(new XYZ(20,0,0))<1e-6,"Avoid tiny rigid fragment at split");
   RouteGeometry.SplitFlex(flexRoute,100,1,out rigid,out flex);
   Check(rigid.Count==1 && flex.Count==3,"Short route uses flex from A");
   RouteGeometry.TerminalFlex(flexRoute,null,2,1,out rigid,out flex);
   Near(rigid.Last().X,17,"Terminal splice before drop");
   Near(flex[0].X,19,"Round duct ends before final bend");
   Check(flex.Count==3,"Flex retains corner guide");
   RouteGeometry.TerminalFlex(new List<XYZ>{Zero,new XYZ(20,0,0)},null,2,1,out rigid,out flex);
   Check(flex.Count==2,"Straight terminal flex supported");
   RouteGeometry.TerminalFlex(flexRoute,new XYZ(10,0,0),2,1,out rigid,out flex);
   Check(rigid.Last().X>=10,"Waypoint remains on rigid path");
   bool closeRejected=false;
   try {RouteGeometry.TerminalFlex(flexRoute,new XYZ(20,0,0),2,1,out rigid,out flex);}
   catch(InvalidOperationException){closeRejected=true;}
   Check(closeRejected,"Must not silently discard terminal waypoint");
   Console.WriteLine("PASS: "+count+" assertions: angle priority, terminal flex, waypoint preservation, no slope, endpoints, waypoints, up/down clash avoidance, blocked paths, clearances and flex splitting.");
  }
 }
}
'@
Add-Type -TypeDefinition ($support + "`n" + $planner.Substring($planner.IndexOf('namespace MEP_A_to_B')))
[MEP_A_to_B.GeometryTests]::Run()


