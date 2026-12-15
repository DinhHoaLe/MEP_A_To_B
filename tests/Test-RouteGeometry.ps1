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
   Check(route!=null,"Expected a route; boxes: "+String.Join(",",boxes.Select(box=>box.Label)));
   for(int i=1;i<route.Count;i++) {
    Check(RouteGeometry.IsOrthogonalOr45(route[i]-route[i-1]),"Unexpected 3D slope outside the allowed 45-degree elevation ramp");
    Check(!boxes.Any(box=>box.Hits(route[i-1],route[i])),"Route hits obstacle");
   }
  }
  public static void Run() {
   foreach(double yaw in new[]{0.0,0.37,1.2,2.8}) foreach(double scale in new[]{1.0,1000.0}) {
    var h=new XYZ(Math.Cos(yaw),Math.Sin(yaw),0);var across=new XYZ(-h.Y,h.X,0);
    var end=(h*20+across*10)*scale+new XYZ(0,0,-8);
    var route=RouteGeometry.Plan(Zero,h,false,end,new XYZ(0,0,1),2,Empty,5);
    Near(RouteGeometry.Length(route),30*scale+8,"Picked 90-degree corner followed by vertical terminal drop");
    Near(route[route.Count-2].Z,0,"Vertical connector approach follows exact picked plan route");Clear(route,Empty);
    var straight=RouteGeometry.Plan(Zero,h,false,h*20,null,2,Empty,5);
    Check(straight.Count==2,"Straight source continuation must stay one segment");
    var targetDir=new XYZ(0,0,1);
    var drop=RouteGeometry.Plan(Zero,h,false,end,targetDir,2,Empty,5);
    Near(drop[drop.Count-2].Z,0,"Diffuser drop must be last");Clear(drop,Empty);
    Check(RouteGeometry.Valid(drop,h,-targetDir,1),"Destination approach direction");
   }
   var right=new List<XYZ>{Zero,new XYZ(10,0,0),new XYZ(10,10,0)};
   var diagonal=new List<XYZ>{Zero,new XYZ(10,10,0)};
   Check(RouteGeometry.Compare(diagonal,right,East)>0,"Angle classes must outrank length");
   var raised=new List<XYZ>{Zero,new XYZ(2,0,0),new XYZ(2,0,2),new XYZ(10,0,2),new XYZ(10,0,0),new XYZ(10,10,0)};
   Check(RouteGeometry.Compare(right,raised,East)<0,"Prefer same-plane route over elevation detour");
   Check(RouteGeometry.ContainsOrigin2D(new XYZ(-1,-1,0),new XYZ(1,-1,0),new XYZ(0,1,0)),"Terminal projected face hit");
   Check(RouteGeometry.ContainsOrigin2D(new XYZ(0,1,0),new XYZ(1,-1,0),new XYZ(-1,-1,0)),"Face hit independent of winding");
   Check(!RouteGeometry.ContainsOrigin2D(new XYZ(1,1,0),new XYZ(2,1,0),new XYZ(1,2,0)),"Outside terminal projection");
   Check(!RouteGeometry.ContainsOrigin2D(new XYZ(-1,0,0),new XYZ(0,0,0),new XYZ(1,0,0)),"Degenerate projection must not select terminal");
   double offset=(20-10*Math.Sqrt(2))/2;
   var equalOdd=new List<XYZ>{Zero,new XYZ(offset,-offset,0),new XYZ(10,10-2*offset,0),new XYZ(10,10,0)};
   var equal90=new List<XYZ>{Zero,new XYZ(10,0,0),new XYZ(10,10,0)};
   Check(RouteGeometry.Valid(equalOdd,East,null,1) && RouteGeometry.Valid(equal90,East,null,1),"Equal-length alternatives must both be feasible");
   Near(RouteGeometry.Length(equalOdd),RouteGeometry.Length(equal90),"Tie fixture");
   Check(RouteGeometry.Compare(equal90,equalOdd,East)<0,"90 degrees breaks equal-length ties");
   var ninety=RouteGeometry.Plan(Zero,East,false,new XYZ(0,20,-10),new XYZ(0,0,-1),2,Empty,5);
   Check(ninety.Count==3,"No unnecessary straight stub at A");
   bool rejected=false;try {RouteGeometry.Plan(Zero,East,false,new XYZ(20,10,-8),new XYZ(1,0,1).Normalize(),2,Empty,5);}catch(InvalidOperationException) {rejected=true;}
   Check(rejected,"Tilted rigid destination rejected");
   foreach(double angle in new[]{0.0,45.0,37.0}) {
    var dir=-new XYZ(Math.Cos(angle*Math.PI/180),Math.Sin(angle*Math.PI/180),0);
    if(angle==0) {
     var route=RouteGeometry.Plan(Zero,East,false,new XYZ(20,10,-8),new XYZ(0,0,1),2,Empty,5);
     Check(RouteGeometry.Valid(route,East,-new XYZ(0,0,1),1),"Vertical air terminal connector approach");Clear(route,Empty);
    }
   }
   var beam=new RouteBox(new XYZ(8,-2,-1),new XYZ(12,2,2),"beam");
   var boxes=new List<RouteBox>{beam};
   var detour=RouteGeometry.Avoid(Zero,new XYZ(20,0,0),boxes,1,5);
   Clear(detour,boxes);Near(RouteGeometry.Length(detour),20+2*Math.Ceiling(1.01/RouteGeometry.DropStep-1e-6)*RouteGeometry.DropStep,"Prefer 90-degree vertical clash bypass");
   Check(detour.Any(p=>p.Z<0),"Downward path expected");
   Check(detour[1].Z==0 && detour[detour.Count-2].Z==0,"Keep horizontal approach at both ends");
   boxes.Add(new RouteBox(new XYZ(0,-3,-3),new XYZ(20,3,-0.5),"floor"));
   detour=RouteGeometry.Avoid(Zero,new XYZ(20,0,0),boxes,1,5);
   Check(detour==null,"Downward clearance flow fails when a floor blocks the drop");
   boxes.Add(new RouteBox(new XYZ(0,-3,0.5),new XYZ(20,3,5),"ceiling"));
   Check(RouteGeometry.Avoid(Zero,new XYZ(20,0,0),boxes,1,5)==null,"No clearance above or below must fail");
   Check(RouteGeometry.Avoid(Zero,new XYZ(20,0,0),new List<RouteBox>{beam},1,0.5)==null,"Respect offset limit");
   Check(RouteGeometry.Avoid(new XYZ(10,0,-5),new XYZ(10,0,5),new List<RouteBox>{beam},1,10)==null,"Cannot clear a vertical clash by vertical translation");
   var two=new List<RouteBox>{beam,new RouteBox(new XYZ(13,-2,-2),new XYZ(16,2,1))};
   Clear(RouteGeometry.Avoid(Zero,new XYZ(25,0,0),two,1,5),two);
   var expanded=beam.Expanded(1);
   Check(!beam.Hits(new XYZ(0,2.5,0),new XYZ(20,2.5,0)) && expanded.Hits(new XYZ(0,2.5,0),new XYZ(20,2.5,0)),"Duct radius and clearance must expand obstacles");
   var envelope=beam.Expanded(2,1);
   Near(envelope.Min.X,beam.Min.X-2,"Use horizontal duct envelope on plan axes");
   Near(envelope.Min.Z,beam.Min.Z-1,"Use actual duct height envelope on Z");
   // Picked straight line remains the plan corridor; clash recovery changes only Z.
   var wideBeam=new RouteBox(new XYZ(8,-100,-1),new XYZ(12,100,2));
   var blockedPlan=RouteGeometry.Plan(Zero,East,false,new XYZ(20,0,0),null,2,new List<RouteBox>{wideBeam},5);
   Clear(blockedPlan,new List<RouteBox>{wideBeam});
   Check(blockedPlan.All(p=>Math.Abs(p.Y)<1e-8),"Clash detour preserves picked XY corridor");
   var thin=new List<RouteBox>{new RouteBox(new XYZ(8,-2,-0.1),new XYZ(12,2,0.1))};
   Clear(RouteGeometry.Avoid(Zero,new XYZ(20,0,0),thin,1,5),thin);
   var waypoints=new[]{new XYZ(10,0,0),new XYZ(20,10,0),new XYZ(25,15,0)};
   var chain=new List<XYZ>{Zero};var heading=East;
   foreach(var point in waypoints) {
    var leg=RouteGeometry.Plan(chain.Last(),heading,false,point,null,2,Empty,5);
    chain.AddRange(leg.Skip(1));heading=(chain.Last()-chain[chain.Count-2]).Normalize();
    Near(chain.Last().DistanceTo(point),0,"Visit each waypoint in order");
   }
   Check(RouteGeometry.Valid(RouteGeometry.Clean(chain),East,null,1),"Waypoint joins remain valid");
   bool mixedElevationRejected=false;
   try {RouteGeometry.Plan(Zero,East,false,new XYZ(20,0,-8),null,2,Empty,5);}catch(InvalidOperationException){mixedElevationRejected=true;}
   Check(mixedElevationRejected,"Only air-terminal connector endpoint may add a vertical drop");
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
   Near(flex[0].X,17,"Flex starts directly at rigid endpoint, no adapter duct");
   Near(rigid.Last().DistanceTo(flex[0]),0,"No hidden rigid gap at terminal flex splice");
   Near(RouteGeometry.Length(rigid)+RouteGeometry.Length(flex),RouteGeometry.Length(flexRoute),"Split accounts for whole route without extra rigid segment");
   Check(flex.Count==3,"Flex retains corner guide");
   RouteGeometry.TerminalFlex(new List<XYZ>{Zero,new XYZ(20,0,0)},null,2,1,out rigid,out flex);
   Check(flex.Count==2,"Straight terminal flex supported");
   Near(rigid.Last().DistanceTo(flex[0]),0,"Straight flex splice is direct too");
   RouteGeometry.TerminalFlex(flexRoute,new XYZ(10,0,0),2,1,out rigid,out flex);
   Check(rigid.Last().X>=10,"Waypoint remains on rigid path");
   bool closeRejected=false;
   try {RouteGeometry.TerminalFlex(flexRoute,new XYZ(20,0,0),2,1,out rigid,out flex);}
   catch(InvalidOperationException){closeRejected=true;}
   Check(closeRejected,"Must not silently discard terminal waypoint");
   Check(RouteGeometry.PreservesDirection(new XYZ(10,0,0),new XYZ(2,0,0),0.01),"Fitting may shorten duct while preserving direction");
   Check(RouteGeometry.PreservesDirection(new XYZ(-10,0,0),new XYZ(-20,0,0),0.01),"Negative world direction is valid");
   Check(!RouteGeometry.PreservesDirection(new XYZ(10,0,0),new XYZ(-2,0,0),0.01),"Catch fitting-induced reversal");
   Check(!RouteGeometry.PreservesDirection(new XYZ(0,0,10),new XYZ(0,0,-2),0.01),"Catch reversed vertical drop");
   Check(!RouteGeometry.PreservesDirection(new XYZ(10,0,0),new XYZ(0.001,0,0),0.01),"Catch fitting consuming remaining straight length");
   Check(!RouteGeometry.PreservesDirection(new XYZ(10,0,0),Zero,0.01),"Catch collapsed duct");
   Check(!RouteGeometry.PreservesDirection(new XYZ(10,0,0),new XYZ(2,0,1),0.01),"Catch unintended slope after fitting");
   // Regressions: near-aligned points previously lost their L candidate because
   // one leg was shorter than minRun, leaving a pair of long diagonal segments.
   var explicitPoints=new[]{Zero,new XYZ(20,0,0),new XYZ(20,15,0),new XYZ(35,15,0)};
   var explicitChain=new List<XYZ>{explicitPoints[0]};var explicitHeading=East;
   for(int i=1;i<explicitPoints.Length;i++) {
    var segment=RouteGeometry.PlanAligned(explicitPoints[i-1],explicitHeading,false,explicitPoints[i],null,2,Empty,5,East);
    Check(segment.Count==2,"No clash: use exactly the two picked points");
    Near(segment.Last().DistanceTo(explicitPoints[i]),0,"End at the exact picked point");
    explicitChain.AddRange(segment.Skip(1));explicitHeading=(segment.Last()-segment[0]).Normalize();
   }
   Check(explicitChain.SequenceEqual(explicitPoints),"Picked points define the exact plan route");
   var tinyClash=new List<RouteBox>{new RouteBox(new XYZ(9,-1,-1),new XYZ(11,1,2),"beam")};
   var preserved=RouteGeometry.PlanAligned(Zero,East,false,new XYZ(20,0,0),null,2,tinyClash,5,East);
   Check(preserved.All(p=>Math.Abs(p.Y)<1e-8),"Clash bypass cannot shift the picked plan line");
   Check(preserved.Any(p=>p.Z<0),"Clash bypass uses drop/rise instead of horizontal detour");
   Near(preserved.Last().DistanceTo(new XYZ(20,0,0)),0,"Clash bypass returns to the exact waypoint");Clear(preserved,tinyClash);
   var blockedLine=new List<RouteBox>{new RouteBox(new XYZ(0,-1,-1),new XYZ(20,1,2),"full-height obstruction")};
   bool noRoute=false;try {RouteGeometry.PlanAligned(Zero,East,false,new XYZ(20,0,0),null,2,blockedLine,5,East);}catch(InvalidOperationException) {noRoute=true;}
   Check(noRoute,"Report blocked vertical-clearance corridor rather than detour in plan");
   var obliquePick=new XYZ(20,10,0);
   var axisAligned=RouteGeometry.PlanAligned(Zero,East,false,obliquePick,null,2,Empty,5,East);
   Check(axisAligned.Count==3,"Resolve diagonal waypoint delta into two straight runs");
   Near(axisAligned[1].Y,0,"First run follows source duct axis");
   Near(axisAligned[1].X,20,"90-degree corner keeps exact picked coordinate");
   Near(axisAligned.Last().DistanceTo(obliquePick),0,"Orthogonal route reaches the exact picked point");
   var diagonalRightAngles=new List<XYZ>{Zero,new XYZ(10,10,0),new XYZ(20,0,0)};
   Check(!RouteGeometry.IsOrthogonal(diagonalRightAngles,East),"A 90-degree elbow alone does not mean axis-aligned runs");
   var pickedEdge=new XYZ(18,0,0);var terminalPoint=new XYZ(20,0,-3);
   var toEdge=new List<XYZ>{Zero,pickedEdge};
   var pickedFlex=RouteGeometry.FlexFromPickedPoint(toEdge,pickedEdge,terminalPoint);
   Near(pickedFlex[0].DistanceTo(pickedEdge),0,"Flex starts at exact picked terminal edge");
   Near(pickedFlex.Last().DistanceTo(terminalPoint),0,"Flex ends at actual terminal connector");
   Near(toEdge.Last().DistanceTo(pickedEdge),0,"Rigid endpoint is not automatically cut back");
   Check(pickedFlex.Count==2,"No automatic rigid stub or intermediate flex waypoint");
   bool mismatch=false;try {RouteGeometry.FlexFromPickedPoint(toEdge,new XYZ(17,0,0),terminalPoint);}catch(InvalidOperationException){mismatch=true;}
   Check(mismatch,"Do not silently shift user-picked flex start");
   bool coincident=false;try {RouteGeometry.FlexFromPickedPoint(toEdge,pickedEdge,pickedEdge);}catch(InvalidOperationException){coincident=true;}
   Check(coincident,"Reject zero-length flex");
   foreach(double yaw in new[]{0.0,0.4,1.2}) {
    var axis=new XYZ(Math.Cos(yaw),Math.Sin(yaw),0);var side=new XYZ(-axis.Y,axis.X,0);var center=new XYZ(20,10,0);
    var vertices=new List<XYZ>();
    foreach(double x in new[]{-2.0,2.0}) foreach(double y in new[]{-1.0,1.0}) foreach(double z in new[]{-5.0,-4.0}) vertices.Add(center+axis*x+side*y+new XYZ(0,0,z));
    var hull=RouteGeometry.FootprintHull(vertices);
    Check(hull.Count==4,"Rotated terminal footprint keeps its real corners");
    foreach(var approach in new[]{axis,-axis,side,-side}) {
     var start=center+approach*10+new XYZ(0,0,3);
     var clipped=RouteGeometry.StopAtTerminalEdge(new List<XYZ>{start,center+new XYZ(0,0,3)},hull);
     var expected=center+approach*(Math.Abs(approach.DotProduct(axis))>0.9?2:1)+new XYZ(0,0,3);
     Near(clipped.Last().DistanceTo(expected),0,"Stop at near terminal edge for each approach side");
     Near(clipped.Last().Z,3,"Terminal edge uses duct elevation, not diffuser elevation");
     var automaticFlex=RouteGeometry.FlexFromPickedPoint(clipped,clipped.Last(),center+new XYZ(0,0,-4));
     Near(automaticFlex[0].DistanceTo(expected),0,"Automatic Flex starts at computed edge");
    }
   }
   var square=RouteGeometry.FootprintHull(new[]{new XYZ(18,8,0),new XYZ(22,8,0),new XYZ(22,12,0),new XYZ(18,12,0)});
   var turnToTerminal=RouteGeometry.StopAtTerminalEdge(new List<XYZ>{Zero,new XYZ(20,0,0),new XYZ(20,10,0)},square);
   Near(turnToTerminal.Last().DistanceTo(new XYZ(20,8,0)),0,"Use final approach side after a turn");
   Check(turnToTerminal.Count==3,"Preserve routing bend before terminal edge");
   bool insideRejected=false;try {RouteGeometry.StopAtTerminalEdge(new List<XYZ>{new XYZ(20,10,0),new XYZ(21,10,0)},square);}catch(InvalidOperationException){insideRejected=true;}
   Check(insideRejected,"Do not guess approach side from inside terminal");
   Console.WriteLine("PASS: "+count+" assertions: angle priority, terminal flex, waypoint preservation, no slope, endpoints, waypoints, up/down clash avoidance, blocked paths, clearances and flex splitting.");
  }
 }
}
'@
Add-Type -TypeDefinition ($support + "`n" + $planner.Substring($planner.IndexOf('namespace MEP_A_to_B')))
[MEP_A_to_B.GeometryTests]::Run()


