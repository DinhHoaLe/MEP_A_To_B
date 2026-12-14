using System;
using System.Linq;
using System.Collections.Generic;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
namespace MEP_A_to_B {
 [Transaction(TransactionMode.Manual)]
 public class DuctRouteCommand : IExternalCommand {
  static IEnumerable<Connector> Ports(Element e) {
   var m=(e as MEPCurve)?.ConnectorManager ?? (e as FamilyInstance)?.MEPModel?.ConnectorManager;
   return m==null ? Enumerable.Empty<Connector>() : m.Connectors.Cast<Connector>();
  }
  static Connector Pick(UIDocument ui,string prompt) {
   var r=ui.Selection.PickObject(ObjectType.Element,prompt);
   var c=Ports(ui.Document.GetElement(r)).Where(x=>x.Domain==Domain.DomainHvac && x.ConnectorType==ConnectorType.End && !x.IsConnected).OrderBy(x=>x.Origin.DistanceTo(r.GlobalPoint)).FirstOrDefault();
   if(c==null) throw new InvalidOperationException("Element " + r.ElementId + " không có connector HVAC dạng End còn trống. Kiểm tra connector trong family và các kết nối hiện có.");
   if(c.Shape!=ConnectorProfileType.Round && c.Shape!=ConnectorProfileType.Rectangular) throw new InvalidOperationException("Connector " + r.ElementId + " có tiết diện " + c.Shape + ". Chỉ hỗ trợ tròn và chữ nhật.");
   return c;
  }
  static Connector Near(Duct d,XYZ p) { return Ports(d).OrderBy(c=>c.Origin.DistanceTo(p)).First(); }
  public Result Execute(ExternalCommandData data,ref string message,ElementSet elements) {
   var ui=data.Application.ActiveUIDocument; if(ui==null) return Result.Cancelled;
   var doc=ui.Document;
   try {
    var a=Pick(ui,"Chọn gần connector A");
    var dlg=new TaskDialog("Duct A to B") { MainInstruction="Chọn B",CommonButtons=TaskDialogCommonButtons.Cancel };
    dlg.AddCommandLink(TaskDialogCommandLinkId.CommandLink1,"Điểm trên work plane");
    dlg.AddCommandLink(TaskDialogCommandLinkId.CommandLink2,"Connector element");
    var choice=dlg.Show(); Connector b=null; XYZ end;
    if(choice==TaskDialogResult.CommandLink1) end=ui.Selection.PickPoint("Chọn điểm B trên work plane");
    else if(choice==TaskDialogResult.CommandLink2) { b=Pick(ui,"Chọn connector B"); end=b.Origin; }
    else return Result.Cancelled;
    if(b!=null && (a.Owner.Id==b.Owner.Id || a.DuctSystemType!=b.DuctSystemType)) throw new InvalidOperationException("Hai đầu phải khác element và cùng loại hệ thống HVAC.");
    var source=a.Owner as Duct;
    var type=source!=null ? (DuctType)doc.GetElement(source.GetTypeId()) : new FilteredElementCollector(doc).OfClass(typeof(DuctType)).Cast<DuctType>().FirstOrDefault(t=>t.Shape==a.Shape);
    var system=new FilteredElementCollector(doc).OfClass(typeof(MechanicalSystemType)).Cast<MechanicalSystemType>().FirstOrDefault(t=>t.SystemClassification.ToString()==a.DuctSystemType.ToString());
    var level=new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().OrderBy(l=>Math.Abs(l.Elevation-a.Origin.Z)).FirstOrDefault();
    if(type==null || system==null || level==null) throw new InvalidOperationException("Thiếu duct type, system type hoặc level phù hợp.");
    double lead=Math.Max(1,2*Math.Max(Size(a),b==null?0:Size(b)));
    var p=Plan(a,b,end,lead);
    if(TaskDialog.Show("Tạo duct", "Đi ngang trước, đổi cao độ bằng đoạn đứng gần B. Ưu tiên góc 90°, 45°, 60°, 30°, rồi các góc chuẩn khác trước góc lẻ. Không tạo đoạn đệm tại duct có sẵn; đoạn thẳng cùng hướng sẽ kéo dài duct gốc. Type: "+type.Name+". Chưa kiểm tra va chạm; cao độ điểm B theo work plane.",TaskDialogCommonButtons.Ok|TaskDialogCommonButtons.Cancel)!=TaskDialogResult.Ok) return Result.Cancelled;
    using(var tx=new Transaction(doc,"Duct A to B")) {
     tx.Start();
     try {
      var changedDucts=new List<Duct>();
      // Reuse a straight source instead of adding a redundant collinear duct.
      if(source!=null && (p[1]-p[0]).Normalize().DotProduct(Direction(a))>1-1e-8) {
       var location=source.Location as LocationCurve;
       var line=location==null?null:location.Curve as Line;
       if(line==null) throw new InvalidOperationException("Không thể kéo dài duct nguồn không phải đoạn thẳng.");
       bool atStart=line.GetEndPoint(0).DistanceTo(a.Origin)<line.GetEndPoint(1).DistanceTo(a.Origin);
       location.Curve=atStart?Line.CreateBound(p[1],line.GetEndPoint(1)):Line.CreateBound(line.GetEndPoint(0),p[1]);
       doc.Regenerate();
       a=Near(source,p[1]);
       p.RemoveAt(0);
       changedDucts.Add(source);
      }
      var ducts=new List<Duct>();
      for(int i=1;i<p.Count;i++) {
       var d=Duct.Create(doc,system.Id,type.Id,level.Id,p[i-1],p[i]);
       if(a.Shape==ConnectorProfileType.Round) d.get_Parameter(BuiltInParameter.RBS_CURVE_DIAMETER_PARAM).Set(a.Radius*2);
       else {
        d.get_Parameter(BuiltInParameter.RBS_CURVE_WIDTH_PARAM).Set(a.Width);
        d.get_Parameter(BuiltInParameter.RBS_CURVE_HEIGHT_PARAM).Set(a.Height);
       }
       ducts.Add(d);
       changedDucts.Add(d);
      }
      doc.Regenerate();
      if(ducts.Count>0 && a.Shape==ConnectorProfileType.Rectangular && Opposed(Near(ducts[0],a.Origin),a)) Align(doc,ducts[0],a);
      if(ducts.Count>0 && b!=null && a.Shape==ConnectorProfileType.Rectangular && b.Shape==ConnectorProfileType.Rectangular && Opposed(Near(ducts.Last(),b.Origin),b)) {
       bool fixedAtA=ducts.Count==1 && Opposed(Near(ducts[0],a.Origin),a);
       if(fixedAtA && Math.Abs(Near(ducts[0],b.Origin).CoordinateSystem.BasisX.Normalize().DotProduct(b.CoordinateSystem.BasisX.Normalize()))<.999999)
        throw new InvalidOperationException("Hai đầu chữ nhật thẳng hàng nhưng bị xoắn tiết diện. Cần fitting xoắn chuyên dụng; elbow thông thường không xử lý được.");
       if(!fixedAtA) Align(doc,ducts.Last(),b);
      }
      for(int i=1;i<ducts.Count;i++) {
       try { doc.Create.NewElbowFitting(Near(ducts[i-1],p[i]),Near(ducts[i],p[i])); }
       catch(Exception ex) {
        double angle=(p[i]-p[i-1]).Normalize().AngleTo((p[i+1]-p[i]).Normalize())*180/Math.PI;
        throw new InvalidOperationException("Không tạo được elbow tại góc số "+i+" ("+angle.ToString("0.##")+"°). Kiểm tra góc hỗ trợ của family, hướng tiết diện chữ nhật và chiều dài lắp fitting. "+ex.Message,ex);
       }
      }
      if(ducts.Count>0) Join(doc,Near(ducts[0],a.Origin),a,"A");
      if(b!=null) Join(doc,ducts.Count>0?Near(ducts.Last(),b.Origin):a,b,"B");
      doc.Regenerate();
      if((ducts.Count>0 && !a.IsConnected) || (b!=null && !b.IsConnected)) throw new InvalidOperationException("Không kết nối được hai đầu.");
      foreach(var duct in changedDucts) {
       var curve=((LocationCurve)duct.Location).Curve;
       if(!LevelOrVertical(curve.GetEndPoint(1)-curve.GetEndPoint(0))) throw new InvalidOperationException("Fitting làm duct bị dốc. Đã hủy tuyến; hãy kiểm tra family fitting và khoảng trống.");
      }
      if(tx.Commit()!=TransactionStatus.Committed) throw new InvalidOperationException("Revit không chấp nhận tuyến.");
     } catch { if(tx.GetStatus()==TransactionStatus.Started) tx.RollBack(); throw; }
    }
    return Result.Succeeded;
   } catch(Autodesk.Revit.Exceptions.OperationCanceledException) { return Result.Cancelled; }
   catch(Exception ex) { message=ex.Message; TaskDialog.Show("Duct A to B",ex.Message); return Result.Failed; }
  }
  static XYZ Direction(Connector c) {
   return c.CoordinateSystem.BasisZ.Normalize();
  }
  // Gravity stays on model Z. All new runs are horizontal or vertical.
  static List<XYZ> Plan(Connector a,Connector b,XYZ end,double lead) {
   var direction=Direction(a);
   var candidates=new List<List<XYZ>>();
   if(b!=null && !LevelOrVertical(Direction(b))) throw new InvalidOperationException("Connector B bị nghiêng theo cao độ. Chế độ không dốc cần connector B nằm ngang hoặc đứng; hãy chỉnh connector/đặt fitting thích hợp trước.");
   foreach(double factor in new[]{1.0,2.0,0.5}) {
    // A duct already supplies the straight run needed by its elbow.
    var exit=a.Origin;
    if(!(a.Owner is Duct) && LevelOrVertical(direction)) exit=exit+direction*lead*factor;
    var entry=b==null?end:end+Direction(b)*lead*factor;
    var above=new XYZ(entry.X,entry.Y,exit.Z);
    candidates.Add(new List<XYZ>{a.Origin,exit,above,entry,end});
    candidates.Add(new List<XYZ>{a.Origin,exit,new XYZ(entry.X,exit.Y,exit.Z),above,entry,end});
    candidates.Add(new List<XYZ>{a.Origin,exit,new XYZ(exit.X,entry.Y,exit.Z),above,entry,end});
    var horizontal=new XYZ(direction.X,direction.Y,0);
    if(horizontal.DistanceTo(new XYZ(0,0,0))>1e-8) {
     var along=horizontal.Normalize(); var across=new XYZ(-along.Y,along.X,0); var delta=above-exit;
     candidates.Add(new List<XYZ>{a.Origin,exit,exit+along*delta.DotProduct(along),above,entry,end});
     candidates.Add(new List<XYZ>{a.Origin,exit,exit+across*delta.DotProduct(across),above,entry,end});
     // Intersect two horizontal rays. Their headings are generated from the
     // source direction and preferred elbow angles, not global compass bearings.
     var starts=new List<double>{0};
     foreach(double degrees in PreferredAngles) { starts.Add(degrees); starts.Add(-degrees); }
     foreach(double startDegrees in starts) {
      var u=RotateXY(along,startDegrees);
      foreach(double turn in PreferredAngles) foreach(double sign in new[]{-1.0,1.0}) {
       var v=RotateXY(u,turn*sign);
       double determinant=u.X*v.Y-u.Y*v.X;
       if(Math.Abs(determinant)<1e-10) continue;
       double first=(delta.X*v.Y-delta.Y*v.X)/determinant;
       double second=(u.X*delta.Y-u.Y*delta.X)/determinant;
       if(first<lead/2 || second<lead/2) continue;
       candidates.Add(new List<XYZ>{a.Origin,exit,exit+u*first,above,entry,end});
      }
     }
    }
   }
   List<XYZ> best=null; double bestScore=double.MaxValue;
   int[] bestAngles=null;
   foreach(var route in candidates) {
    for(int i=route.Count-1;i>0;i--) if(route[i].DistanceTo(route[i-1])<1e-6) route.RemoveAt(i);
    for(int i=1;i<route.Count-1;) {
     if((route[i]-route[i-1]).Normalize().DotProduct((route[i+1]-route[i]).Normalize())>1-1e-10) route.RemoveAt(i); else i++;
    }
    if(route.Count<2) continue;
    double startAngle=direction.AngleTo((route[1]-route[0]).Normalize());
    if(startAngle>Math.PI/2+1e-6 || (startAngle>1e-6 && startAngle<Math.PI/90)) continue;
    if(b!=null && (route[route.Count-1]-route[route.Count-2]).Normalize().DotProduct(-Direction(b))<1-1e-8) continue;
    bool valid=true; double length=0;
    for(int i=1;i<route.Count;i++) {
     double segment=route[i].DistanceTo(route[i-1]); length+=segment;
     if(segment<lead/2 || !LevelOrVertical(route[i]-route[i-1])) { valid=false; break; }
     if(i<route.Count-1) {
      double angle=(route[i]-route[i-1]).Normalize().AngleTo((route[i+1]-route[i]).Normalize());
      if(angle<Math.PI/90 || angle>Math.PI/2+1e-6) { valid=false; break; }
     }
    }
    // Compare angle classes lexicographically, worst class first. No distance
    // saving can make an irregular elbow beat a feasible all-90-degree route.
    var angleCounts=PlanarAngleCounts(route,direction);
    // Within the same angle class, horizontal travel before height change wins.
    double earlyVertical=0;
    for(int i=1;i<route.Count;i++) {
     if(Math.Abs(route[i].Z-route[i-1].Z)>1e-6) {
      for(int j=i+1;j<route.Count;j++) if(Math.Abs(route[j].Z-route[j-1].Z)<1e-6) earlyVertical+=route[j].DistanceTo(route[j-1]);
      break;
     }
    }
    double score=length+(route.Count-2)*lead+earlyVertical*1000;
    int comparison=bestAngles==null?-1:CompareAngles(angleCounts,bestAngles);
    if(valid && (comparison<0 || (comparison==0 && score<bestScore))) { best=route; bestScore=score; bestAngles=angleCounts; }
   }
   if(best==null) throw new InvalidOperationException("Chưa tìm được tuyến ngang-trước/đứng-sau đủ chỗ cho fitting. Không tạo tuyến dốc thay thế. Thử tăng khoảng cách hoặc chỉnh hướng connector B.");
   return best;
  }
  static bool LevelOrVertical(XYZ v) {
   return Math.Abs(v.Z)<1e-6 || Math.Sqrt(v.X*v.X+v.Y*v.Y)<1e-6;
  }
  static readonly double[] PreferredAngles={90,45,60,30,15,75,10,20,40,50,70,80};
  static XYZ RotateXY(XYZ v,double degrees) {
   double radians=degrees*Math.PI/180;
   return new XYZ(v.X*Math.Cos(radians)-v.Y*Math.Sin(radians),v.X*Math.Sin(radians)+v.Y*Math.Cos(radians),0);
  }
  static int[] PlanarAngleCounts(List<XYZ> route,XYZ initialDirection) {
   var counts=new int[PreferredAngles.Length+1];
   var previous=initialDirection.Normalize();
   for(int i=1;i<route.Count;i++) {
    var next=(route[i]-route[i-1]).Normalize();
    if(Math.Abs(previous.Z)<1e-8 && Math.Abs(next.Z)<1e-8) {
     double degrees=previous.AngleTo(next)*180/Math.PI;
     if(degrees>1e-5) {
      int rank=PreferredAngles.Length;
      for(int j=0;j<PreferredAngles.Length;j++) if(Math.Abs(degrees-PreferredAngles[j])<1e-4) { rank=j; break; }
      counts[rank]++;
     }
    }
    previous=next;
   }
   return counts;
  }
  static int CompareAngles(int[] left,int[] right) {
   // 90-degree bend count is deliberately left to length/fitting score:
   // a straight route does not need an artificial elbow to get priority.
   for(int i=left.Length-1;i>0;i--) if(left[i]!=right[i]) return left[i].CompareTo(right[i]);
   return 0;
  }
  static double Size(Connector c) { return c.Shape==ConnectorProfileType.Round?c.Radius*2:Math.Max(c.Width,c.Height); }
  static bool SameProfile(Connector x,Connector y) {
   if(x.Shape!=y.Shape) return false;
   return x.Shape==ConnectorProfileType.Round?Math.Abs(x.Radius-y.Radius)<1e-6:Math.Abs(x.Width-y.Width)<1e-6 && Math.Abs(x.Height-y.Height)<1e-6;
  }
  static void Align(Document doc,Duct duct,Connector target) {
   var c=Near(duct,target.Origin);
   var axis=c.CoordinateSystem.BasisZ.Normalize();
   var x=c.CoordinateSystem.BasisX.Normalize(); var y=target.CoordinateSystem.BasisX.Normalize();
   double angle=Math.Atan2(axis.DotProduct(x.CrossProduct(y)),x.DotProduct(y));
   if(Math.Abs(angle)>1e-8) ElementTransformUtils.RotateElement(doc,duct.Id,Line.CreateUnbound(c.Origin,axis),angle);
   doc.Regenerate();
  }
  static void Join(Document doc,Connector duct,Connector target,string label) {
   try {
    if(!Opposed(duct,target)) {
     if(!SameProfile(duct,target)) throw new InvalidOperationException("Đầu đổi hướng và đổi tiết diện đồng thời cần đoạn tiếp cận cho transition.");
     var elbow=doc.Create.NewElbowFitting(duct,target);
     doc.Regenerate();
     if(elbow==null || !Ports(elbow).Any(c=>c.IsConnectedTo(duct)) || !Ports(elbow).Any(c=>c.IsConnectedTo(target))) throw new InvalidOperationException("Elbow chưa nối đủ hai đầu.");
     return;
    }
    if(SameProfile(duct,target)) {
     if(duct.Shape==ConnectorProfileType.Rectangular && Math.Abs(duct.CoordinateSystem.BasisX.Normalize().DotProduct(target.CoordinateSystem.BasisX.Normalize()))<.999999)
      throw new InvalidOperationException("Hướng xoay tiết diện chữ nhật không khớp. Cần điều chỉnh hướng tuyến/connector.");
     duct.ConnectTo(target);
     doc.Regenerate();
     if(!duct.IsConnectedTo(target)) throw new InvalidOperationException("Kết nối trực tiếp chưa thành công.");
    } else {
     var fitting=doc.Create.NewTransitionFitting(duct,target);
     doc.Regenerate();
     if(fitting==null || !Ports(fitting).Any(c=>c.IsConnectedTo(duct)) || !Ports(fitting).Any(c=>c.IsConnectedTo(target)))
      throw new InvalidOperationException("Transition chưa kết nối đủ hai đầu.");
    }
   } catch(Exception ex) {
    throw new InvalidOperationException("Không nối được đầu "+label+" (element "+target.Owner.Id+"). Kiểm tra family transition, Routing Preferences của duct type và khoảng trống lắp fitting. Chi tiết: "+ex.Message,ex);
   }
  }
  static bool Opposed(Connector a,Connector b) { return Direction(a).DotProduct(Direction(b))<-1+1e-8; }
 }
}
