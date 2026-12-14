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
   return m==null?Enumerable.Empty<Connector>():m.Connectors.Cast<Connector>().Where(c=>c.ConnectorType==ConnectorType.End);
  }
  static Connector Pick(UIDocument ui,string prompt) {
   var r=ui.Selection.PickObject(ObjectType.Element,prompt);
   var c=Ports(ui.Document.GetElement(r)).Where(x=>x.Domain==Domain.DomainHvac && !x.IsConnected).OrderBy(x=>x.Origin.DistanceTo(r.GlobalPoint)).FirstOrDefault();
   if(c==null) throw new InvalidOperationException("Element "+r.ElementId+" không có connector HVAC End còn trống.");
   if(c.Shape!=ConnectorProfileType.Round && c.Shape!=ConnectorProfileType.Rectangular) throw new InvalidOperationException("Chỉ hỗ trợ connector tròn và chữ nhật.");
   return c;
  }
  static Connector Near(Element e,XYZ p) {return Ports(e).OrderBy(c=>c.Origin.DistanceTo(p)).First();}
  static XYZ Direction(Connector c) {return c.CoordinateSystem.BasisZ.Normalize();}
  static double Size(Connector c) {return c.Shape==ConnectorProfileType.Round?c.Radius*2:Math.Max(c.Width,c.Height);}
  static double RadiusEnvelope(Connector c) {return c.Shape==ConnectorProfileType.Round?c.Radius:Math.Sqrt(c.Width*c.Width+c.Height*c.Height)/2;}

  public Result Execute(ExternalCommandData data,ref string message,ElementSet elements) {
   var ui=data.Application.ActiveUIDocument;if(ui==null) return Result.Cancelled;var doc=ui.Document;
   try {
    var a=Pick(ui,"Chọn gần connector A còn trống");
    int sourcePortId=a.Id;var sourceId=new ElementId(a.Owner.Id.IntegerValue);var sourceOrigin=new XYZ(a.Origin.X,a.Origin.Y,a.Origin.Z);
    using(var settings=new RouteOptions(new FilteredElementCollector(doc).OfClass(typeof(FlexDuctType)).Cast<FlexDuctType>())) {
     if(settings.ShowDialog()!=System.Windows.Forms.DialogResult.OK) return Result.Cancelled;
     settings.Waypoints=TaskDialog.Show("Cách vẽ", "Vẽ qua nhiều điểm trên work plane?",TaskDialogCommonButtons.Yes|TaskDialogCommonButtons.No)==TaskDialogResult.Yes;
     var flexTypeId=settings.FlexType==null?null:new ElementId(settings.FlexType.Id.IntegerValue); Connector b;var targets=PickTargets(ui,a.Origin,settings.Waypoints,settings.UseFlex,out b);
     if(targets.Count==0) return Result.Cancelled;
     a=Ports(doc.GetElement(sourceId)).FirstOrDefault(c=>c.Id==sourcePortId); if(a==null || a.IsConnected) throw new InvalidOperationException("Connector A không còn khả dụng.");
     if(b!=null && (a.Owner.Id==b.Owner.Id || a.DuctSystemType!=b.DuctSystemType)) throw new InvalidOperationException("Hai đầu phải khác element và cùng loại hệ thống HVAC.");
     if(settings.UseFlex && (b==null || b.Shape!=ConnectorProfileType.Round)) throw new InvalidOperationException("Flex type phải có tiết diện phù hợp với connector B. Hãy chọn lại Flex type.");
     var source=a.Owner as Duct;
     var sourceCurve=source==null?null:((LocationCurve)source.Location).Curve;
     var sourceFixedEnd=sourceCurve==null?null:new[]{sourceCurve.GetEndPoint(0),sourceCurve.GetEndPoint(1)}.OrderByDescending(p=>p.DistanceTo(sourceOrigin)).First();
     if(source==null && !RouteGeometry.LevelOrVertical(Direction(a))) throw new InvalidOperationException("Connector A bị nghiêng. Hãy đặt fitting chuyển hướng trước khi chạy tuyến ống cứng.");
     var type=source!=null?(DuctType)doc.GetElement(source.GetTypeId()):new FilteredElementCollector(doc).OfClass(typeof(DuctType)).Cast<DuctType>().FirstOrDefault(t=>t.Shape==a.Shape);
     var system=source!=null?doc.GetElement(source.get_Parameter(BuiltInParameter.RBS_DUCT_SYSTEM_TYPE_PARAM).AsElementId()) as MechanicalSystemType:null;
     if(system==null) system=new FilteredElementCollector(doc).OfClass(typeof(MechanicalSystemType)).Cast<MechanicalSystemType>().FirstOrDefault(t=>t.SystemClassification.ToString()==a.DuctSystemType.ToString());
     var level=new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().OrderBy(l=>Math.Abs(l.Elevation-a.Origin.Z)).FirstOrDefault();
     if(type==null || system==null || level==null) throw new InvalidOperationException("Thiếu duct type, system type hoặc level phù hợp.");
     double lead=Math.Max(1,2*Math.Max(Size(a),b==null?0:Size(b)));
     var clashes=ClashModel.Read(doc,a.Owner.Id,b==null?null:b.Owner.Id);
     var obstacles=clashes.Expanded(Math.Max(RadiusEnvelope(a),b==null?0:RadiusEnvelope(b))+settings.Clearance);
     var route=new List<XYZ>{a.Origin};var heading=Direction(a);double lastLegLength=0;
     for(int i=0;i<targets.Count;i++) {
      XYZ endDirection=i==targets.Count-1 && b!=null?Direction(b):null;
      if(settings.UseFlex && endDirection!=null && !RouteGeometry.LevelOrVertical(endDirection)) endDirection=null;
      var leg=RouteGeometry.Plan(route.Last(),heading,i==0 && source==null,targets[i],endDirection,lead,obstacles,settings.MaxOffset);
      lastLegLength=RouteGeometry.Length(leg);
      route.AddRange(leg.Skip(1));heading=(route.Last()-route[route.Count-2]).Normalize();
     }
     List<XYZ> rigid=route,flex=null;
     double roundLength=b==null?0:Math.Max(300/304.8,Size(b)*2);
     if(settings.UseFlex) RouteGeometry.TerminalFlex(route,targets.Count>1?targets[targets.Count-2]:null,
      roundLength,lead/2,out rigid,out flex);
     rigid=RouteGeometry.Clean(rigid);
     string summary="Chiều dài tim tuyến dự kiến: "+(RouteGeometry.Length(route)*304.8).ToString("0")+" mm.\n"+
      "Kết nối: "+(settings.UseFlex?"ống cứng + flex cuối tuyến":"ống cứng")+". Type: "+type.Name+".\n"+
      "Né clash: khoảng hở "+(settings.Clearance*304.8).ToString("0")+" mm; nâng/hạ tối đa "+(settings.MaxOffset*304.8).ToString("0")+" mm mỗi chặng.\n"+
      "Ưu tiên góc 90°, đi ngang trước và đổi cao độ gần B. Hộp bao vật cản có thể lớn hơn hình dạng thực.";
     if(clashes.UnloadedLinks>0) summary+="\nCó "+clashes.UnloadedLinks+" Revit link chưa tải: chưa kiểm tra clash trong các link này.";
     if(settings.UseFlex) summary+="\nChiều dài flex là chiều dài tim trước khi uốn; Revit có thể điều chỉnh đường cong.";
     if(TaskDialog.Show("Tạo tuyến duct",summary,TaskDialogCommonButtons.Ok|TaskDialogCommonButtons.Cancel)!=TaskDialogResult.Ok) return Result.Cancelled;
     using(var tx=new Transaction(doc,"Duct A to B")) {
      tx.Start();
      var failures=new RouteFailures();tx.SetFailureHandlingOptions(tx.GetFailureHandlingOptions().SetFailuresPreprocessor(failures).SetClearAfterRollback(true));
      try {
       var before=new HashSet<int>(new FilteredElementCollector(doc).WhereElementIsNotElementType().ToElementIds().Select(id=>id.IntegerValue));
       var changed=new List<Duct>();
       a=CreateRigid(doc,a,rigid,source,type,system,level,changed,flex==null?b:null);
       if(flex!=null) {
        var roundType=new FilteredElementCollector(doc).OfClass(typeof(DuctType)).Cast<DuctType>().Where(t=>t.Shape==ConnectorProfileType.Round).OrderByDescending(t=>t.RoutingPreferenceManager.GetNumberOfRules(RoutingPreferenceRuleGroupType.Transitions)).ThenBy(t=>t.Name).FirstOrDefault();
        if(roundType==null) throw new InvalidOperationException("Thiếu Duct Type tròn.");
        var roundStart=a.Origin;
        var roundEnd=roundStart+Direction(a)*roundLength;
        var round=Duct.Create(doc,system.Id,roundType.Id,level.Id,roundStart,roundEnd);
        SetSize(round,b);doc.Regenerate();
        Join(doc,Near(round,roundStart),a,"chuyển chữ nhật–tròn");
        changed.Add(round);a=Near(round,roundEnd);
        flex[0]=a.Origin;
        var f=FlexDuct.Create(doc,system.Id,flexTypeId,level.Id,Direction(a),-Direction(b),flex);
        SetSize(f,b);doc.Regenerate();
        Join(doc,Near(f,a.Origin),a,"đầu flex");Join(doc,Near(f,b.Origin),b,"B");
       } else if(b!=null) Join(doc,a,b,"B");
       doc.Regenerate();
       foreach(var duct in changed) {
        var curve=((LocationCurve)duct.Location).Curve;
        if(!RouteGeometry.LevelOrVertical(curve.GetEndPoint(1)-curve.GetEndPoint(0))) throw new InvalidOperationException("Fitting làm ống cứng bị dốc; đã hủy tuyến.");
       }
       if(b!=null && !b.IsConnected) throw new InvalidOperationException("Connector B chưa được nối.");
       var created=new FilteredElementCollector(doc).WhereElementIsNotElementType().Where(e=>!before.Contains(e.Id.IntegerValue) && (e is MEPCurve || e is FamilyInstance)).ToList();
       clashes.Verify(created,settings.Clearance);
       foreach(var duct in changed) {
        var curve=((LocationCurve)duct.Location).Curve;
        var start=duct.Id==sourceId?sourceOrigin:curve.GetEndPoint(0);
        var end=duct.Id==sourceId?new[]{curve.GetEndPoint(0),curve.GetEndPoint(1)}.OrderByDescending(p=>p.DistanceTo(sourceFixedEnd)).First():curve.GetEndPoint(1);
        if(obstacles.Any(o=>o.Hits(start,end))) throw new InvalidOperationException("Ống cứng sau khi lắp fitting chưa đủ khoảng hở; đã hủy tuyến.");
       }
       if(tx.Commit()!=TransactionStatus.Committed) throw new InvalidOperationException("Revit không chấp nhận tuyến. "+failures.Message);
      } catch {if(tx.GetStatus()==TransactionStatus.Started) tx.RollBack();throw;}
     }
    }
    return Result.Succeeded;
   } catch(Autodesk.Revit.Exceptions.OperationCanceledException) {return Result.Cancelled;}
   catch(System.OperationCanceledException) {return Result.Cancelled;}
   catch(Exception ex) {message=ex.Message;TaskDialog.Show("Duct A to B",ex.Message);return Result.Failed;}
  }

  static List<XYZ> PickTargets(UIDocument ui,XYZ origin,bool multiple,bool flex,out Connector b) {
   b=null;var points=new List<XYZ>();
   using(var group=new TransactionGroup(ui.Document,"Chọn điểm trên work plane tạm")) {
    group.Start();
    try {
     if(!multiple) {
      var dlg=new TaskDialog("Chọn B") {MainInstruction="Đích của tuyến",CommonButtons=TaskDialogCommonButtons.Cancel};
      if(!flex) dlg.AddCommandLink(TaskDialogCommandLinkId.CommandLink1,"Điểm trên work plane");
      dlg.AddCommandLink(TaskDialogCommandLinkId.CommandLink2,"Connector thiết bị / ống / miệng gió");
      var result=dlg.Show();
      if(result==TaskDialogResult.CommandLink1) {ChoosePlane(ui,origin);points.Add(ui.Selection.PickPoint("Chọn điểm B"));}
      else if(result==TaskDialogResult.CommandLink2) {b=Pick(ui,"Chọn gần connector B còn trống");points.Add(b.Origin);}
      return points;
     }
     ChoosePlane(ui,origin);
     while(true) {
      try {
       while(true) {
        var p=ui.Selection.PickPoint("Chọn điểm dẫn đường tiếp theo; ESC để đổi work plane hoặc kết thúc");
        if(p.DistanceTo(points.Count==0?origin:points.Last())>RouteGeometry.Epsilon) points.Add(p);
       }
      } catch(Autodesk.Revit.Exceptions.OperationCanceledException) { }
      var next=new TaskDialog("Tuyến nhiều điểm") {MainInstruction="Đã chọn "+points.Count+" điểm",MainContent="Các điểm là vị trí bắt buộc đi qua. Có thể đổi work plane để chọn điểm ở cao độ khác.",CommonButtons=TaskDialogCommonButtons.Cancel};
      next.AddCommandLink(TaskDialogCommandLinkId.CommandLink1,"Đổi work plane và chọn thêm điểm");
      next.AddCommandLink(TaskDialogCommandLinkId.CommandLink2,"Chọn connector B để kết thúc");
      if(!flex && points.Count>0) next.AddCommandLink(TaskDialogCommandLinkId.CommandLink3,"Kết thúc tại điểm cuối");
      var choice=next.Show();
      if(choice==TaskDialogResult.CommandLink1) {ChoosePlane(ui,points.Count==0?origin:points.Last());continue;}
      if(choice==TaskDialogResult.CommandLink2) {b=Pick(ui,"Chọn connector B");if(points.Count==0 || points.Last().DistanceTo(b.Origin)>RouteGeometry.Epsilon) points.Add(b.Origin);return points;}
      if(choice==TaskDialogResult.CommandLink3) return points;
      points.Clear();return points;
     }
    } finally {
     int portId=b==null?-1:b.Id;var id=b==null?null:new ElementId(b.Owner.Id.IntegerValue);var point=b==null?null:new XYZ(b.Origin.X,b.Origin.Y,b.Origin.Z);
     group.RollBack();
     if(id!=null) {b=Ports(ui.Document.GetElement(id)).FirstOrDefault(c=>c.Id==portId);if(b==null) throw new InvalidOperationException("Không tìm lại được connector B.");}
    }
   }
  }
  static void ChoosePlane(UIDocument ui,XYZ anchor) {
   var dlg=new TaskDialog("Chọn work plane") {MainInstruction="Mặt phẳng chọn điểm",CommonButtons=TaskDialogCommonButtons.Cancel};
   dlg.AddCommandLink(TaskDialogCommandLinkId.CommandLink1,"Mặt phẳng ngang qua điểm trước (Z = "+(anchor.Z*304.8).ToString("0")+" mm)");
   dlg.AddCommandLink(TaskDialogCommandLinkId.CommandLink2,"Chọn mặt phẳng trên phần tử trong model");
   if(ui.ActiveView.SketchPlane!=null) dlg.AddCommandLink(TaskDialogCommandLinkId.CommandLink3,"Dùng work plane hiện tại");
   var choice=dlg.Show();Plane plane;
   if(choice==TaskDialogResult.CommandLink3) return;
   if(choice==TaskDialogResult.CommandLink1) plane=Plane.CreateByNormalAndOrigin(XYZ.BasisZ,anchor);
   else if(choice==TaskDialogResult.CommandLink2) {
    var r=ui.Selection.PickObject(ObjectType.Face,"Chọn mặt phẳng làm work plane");
    var face=ui.Document.GetElement(r).GetGeometryObjectFromReference(r) as PlanarFace;
    if(face==null) throw new InvalidOperationException("Hãy chọn một mặt phẳng trong model hiện tại.");
    plane=Plane.CreateByNormalAndOrigin(face.FaceNormal,face.Origin);
   } else throw new System.OperationCanceledException("Đã hủy chọn work plane.");
   using(var tx=new Transaction(ui.Document,"Work plane tạm")) {tx.Start();ui.ActiveView.SketchPlane=SketchPlane.Create(ui.Document,plane);tx.Commit();}
  }

  static Connector CreateRigid(Document doc,Connector a,List<XYZ> points,Duct source,DuctType type,MechanicalSystemType system,Level level,List<Duct> changed,Connector target) {
   var p=new List<XYZ>(points);if(p.Count<2) return a;
   if(source!=null && (p[1]-p[0]).Normalize().DotProduct(Direction(a))>1-1e-8) {
    var location=source.Location as LocationCurve;var line=location==null?null:location.Curve as Line;
    if(line==null) throw new InvalidOperationException("Duct nguồn không phải đoạn thẳng.");
    bool atStart=line.GetEndPoint(0).DistanceTo(a.Origin)<line.GetEndPoint(1).DistanceTo(a.Origin);
    location.Curve=atStart?Line.CreateBound(p[1],line.GetEndPoint(1)):Line.CreateBound(line.GetEndPoint(0),p[1]);
    doc.Regenerate();a=Near(source,p[1]);p.RemoveAt(0);changed.Add(source);
   }
   var ducts=new List<Duct>();
   for(int i=1;i<p.Count;i++) {var duct=Duct.Create(doc,system.Id,type.Id,level.Id,p[i-1],p[i]);SetSize(duct,a);ducts.Add(duct);changed.Add(duct);}
   doc.Regenerate();if(ducts.Count==0) return a;
   if(a.Shape==ConnectorProfileType.Rectangular && Opposed(Near(ducts[0],a.Origin),a)) Align(doc,ducts[0],a);
   if(target!=null && a.Shape==ConnectorProfileType.Rectangular && target.Shape==ConnectorProfileType.Rectangular && Opposed(Near(ducts.Last(),target.Origin),target)) {
    bool fixedAtA=ducts.Count==1 && Opposed(Near(ducts[0],a.Origin),a);
    if(fixedAtA && Math.Abs(Near(ducts[0],target.Origin).CoordinateSystem.BasisX.Normalize().DotProduct(target.CoordinateSystem.BasisX.Normalize()))<.999999) throw new InvalidOperationException("Hai đầu chữ nhật bị xoắn tiết diện; cần fitting xoắn phù hợp.");
    if(!fixedAtA) Align(doc,ducts.Last(),target);
   }
   for(int i=1;i<ducts.Count;i++) Join(doc,Near(ducts[i-1],p[i]),Near(ducts[i],p[i]),"góc "+i);
   Join(doc,Near(ducts[0],a.Origin),a,"A");return Near(ducts.Last(),p.Last());
  }
  static void SetSize(MEPCurve duct,Connector c) {
   if(c.Shape==ConnectorProfileType.Round) duct.get_Parameter(BuiltInParameter.RBS_CURVE_DIAMETER_PARAM).Set(c.Radius*2);
   else {duct.get_Parameter(BuiltInParameter.RBS_CURVE_WIDTH_PARAM).Set(c.Width);duct.get_Parameter(BuiltInParameter.RBS_CURVE_HEIGHT_PARAM).Set(c.Height);}
  }
  static bool SameProfile(Connector a,Connector b) {
   if(a.Shape!=b.Shape) return false;
   return a.Shape==ConnectorProfileType.Round?Math.Abs(a.Radius-b.Radius)<1e-6:Math.Abs(a.Width-b.Width)<1e-6 && Math.Abs(a.Height-b.Height)<1e-6;
  }
  static bool Opposed(Connector a,Connector b) {return Direction(a).DotProduct(Direction(b))<-1+1e-8;}
  static void Align(Document doc,Duct duct,Connector target) {
   var c=Near(duct,target.Origin);var axis=Direction(c);var x=c.CoordinateSystem.BasisX.Normalize();var y=target.CoordinateSystem.BasisX.Normalize();
   double angle=Math.Atan2(axis.DotProduct(x.CrossProduct(y)),x.DotProduct(y));
   if(Math.Abs(angle)>1e-8) ElementTransformUtils.RotateElement(doc,duct.Id,Line.CreateUnbound(c.Origin,axis),angle);doc.Regenerate();
  }
  static void Join(Document doc,Connector duct,Connector target,string label) {
   int targetId=target.Owner.Id.IntegerValue;
   try {
    FamilyInstance fitting=null;
    if(!Opposed(duct,target)) {
     if(!SameProfile(duct,target)) throw new InvalidOperationException("Đổi hướng và đổi tiết diện cùng lúc cần đoạn tiếp cận cho transition.");
     fitting=doc.Create.NewElbowFitting(duct,target);
    } else if(SameProfile(duct,target)) {
     if(duct.Shape==ConnectorProfileType.Rectangular && Math.Abs(duct.CoordinateSystem.BasisX.Normalize().DotProduct(target.CoordinateSystem.BasisX.Normalize()))<.999999) throw new InvalidOperationException("Hướng xoay tiết diện chữ nhật không khớp.");
     duct.ConnectTo(target);
    } else fitting=doc.Create.NewTransitionFitting(duct,target);
    doc.Regenerate();
    if(fitting==null) {
     bool connected=duct.IsConnectedTo(target) || duct.AllRefs.Cast<Connector>()
      .Where(c=>c.Owner is FamilyInstance).Any(c=>Ports(c.Owner).Any(port=>port.IsConnectedTo(target)));
     if(!connected) throw new InvalidOperationException("Kết nối trực tiếp chưa thành công.");
    }
    else if(!Ports(fitting).Any(c=>c.IsConnectedTo(duct)) || !Ports(fitting).Any(c=>c.IsConnectedTo(target))) throw new InvalidOperationException("Fitting chưa nối đủ hai đầu.");
   } catch(Exception ex) {throw new InvalidOperationException("Không nối được "+label+" (element "+targetId+"). Kiểm tra family, Routing Preferences và chỗ lắp fitting. "+ex.Message,ex);}
  }
  sealed class RouteFailures : IFailuresPreprocessor {
   public string Message="";
   public FailureProcessingResult PreprocessFailures(FailuresAccessor accessor) {
    var errors=accessor.GetFailureMessages().Where(f=>f.GetSeverity()==FailureSeverity.Error).ToList();
    if(errors.Count==0) return FailureProcessingResult.Continue;
    Message=string.Join("; ",errors.Select(f=>f.GetDescriptionText()));return FailureProcessingResult.ProceedWithRollBack;
   }
  }
 }
}



