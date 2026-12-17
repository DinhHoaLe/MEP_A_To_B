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
   var r=ui.Selection.PickObject(ObjectType.Element,new SourceFilter(),prompt);
   var c=Ports(ui.Document.GetElement(r)).Where(x=>x.Domain==Domain.DomainHvac && !x.IsConnected).OrderBy(x=>x.Origin.DistanceTo(r.GlobalPoint)).FirstOrDefault();
   if(c==null) throw new InvalidOperationException("Element "+r.ElementId+" không có connector HVAC End còn trống.");
   if(c.Shape!=ConnectorProfileType.Round && c.Shape!=ConnectorProfileType.Rectangular) throw new InvalidOperationException("Chỉ hỗ trợ connector tròn và chữ nhật.");
   return c;
  }
  static Connector Near(Element e,XYZ p) {return Ports(e).OrderBy(c=>c.Origin.DistanceTo(p)).First();}
  static XYZ Direction(Connector c) {return c.CoordinateSystem.BasisZ.Normalize();}
  // Store identity, never a live connector wrapper, across Revit mutations.
  sealed class PortKey {
   public readonly int OwnerId,PortId;
   public PortKey(Connector port) {OwnerId=port.Owner.Id.IntegerValue;PortId=port.Id;}
   public Connector Resolve(Document doc) {
    var owner=doc.GetElement(new ElementId(OwnerId));
    if(owner==null || !owner.IsValidObject) throw new InvalidOperationException("Element "+OwnerId+" đã bị Revit xóa/hoàn tác khi lắp fitting.");
    var port=Ports(owner).FirstOrDefault(c=>c.Id==PortId);
    if(port==null || !port.IsValidObject) throw new InvalidOperationException("Connector "+OwnerId+":"+PortId+" không còn tồn tại sau khi lắp fitting.");
    return port;
   }
  }
  static double Size(Connector c) {return c.Shape==ConnectorProfileType.Round?c.Radius*2:Math.Max(c.Width,c.Height);}
  sealed class FittingRouteException : InvalidOperationException {
   public FittingRouteException(string message,Exception inner=null):base(message,inner) {}
  }
  sealed class DuctAxis {
   readonly PortKey first,last;
   readonly XYZ direction;
   readonly double length;
   public DuctAxis(Duct duct) {
    if(duct==null) return;
    var ports=Ports(duct).OrderBy(c=>c.Id).ToList();
    if(ports.Count!=2) throw new InvalidOperationException("Duct "+duct.Id+" không có đúng hai đầu nối.");
    first=new PortKey(ports[0]);last=new PortKey(ports[1]);
    direction=ports[1].Origin-ports[0].Origin;length=direction.GetLength();
   }
   public void Verify(Document doc,string label) {
    if(first==null) return;
    var vector=last.Resolve(doc).Origin-first.Resolve(doc).Origin;
    if(!RouteGeometry.PreservesDirection(direction,vector,doc.Application.ShortCurveTolerance))
     throw new FittingRouteException("Fitting tại "+label+" làm duct "+first.OwnerId+" bị đảo hướng hoặc hết chiều dài thẳng. Trước: "+(length*304.8).ToString("0")+" mm; sau: "+(vector.GetLength()*304.8).ToString("0")+" mm.");
   }
  }
  static double HorizontalEnvelope(Connector c) {return c.Shape==ConnectorProfileType.Round?c.Radius:Math.Sqrt(c.Width*c.Width+c.Height*c.Height)/2;}
  static double VerticalEnvelope(Connector c) {return c.Shape==ConnectorProfileType.Round?c.Radius:Math.Max(c.Width,c.Height)/2;}
  static Reference PickTargetElement(UIDocument ui,Connector source) {
   return ui.Selection.PickObject(ObjectType.Element,new TargetConnectorFilter(source.Owner.Id),
    "Chọn element B có connector HVAC còn trống; nhấn ESC để chuyển sang vẽ qua các điểm/miệng gió");
  }

  static Connector PickTargetConnector(UIDocument ui,Connector source,Reference reference) {
   var owner=ui.Document.GetElement(reference.ElementId);
   if(owner==null || owner.Id==source.Owner.Id) throw new InvalidOperationException("Element B phải khác element A.");
   var candidates=Ports(owner).Where(c=>c.Domain==Domain.DomainHvac && !c.IsConnected &&
    (c.Shape==ConnectorProfileType.Round || c.Shape==ConnectorProfileType.Rectangular)).ToList();
   if(candidates.Count==0) throw new InvalidOperationException("Element "+owner.Id+" không có connector HVAC End tròn/chữ nhật còn trống.");
   if(candidates.Count>2) {
    using(var picker=new ConnectorPickerForm(candidates)) {
     if(picker.ShowDialog()!=System.Windows.Forms.DialogResult.OK) throw new System.OperationCanceledException("Đã hủy chọn connector đích.");
     return picker.SelectedConnector;
    }
   }
   XYZ picked=reference.GlobalPoint??source.Origin;
   return candidates.OrderBy(c=>c.Origin.DistanceTo(picked)).First();
  }

  public Result Execute(ExternalCommandData data,ref string message,ElementSet elements) {
   var ui=data.Application.ActiveUIDocument;if(ui==null) return Result.Cancelled;var doc=ui.Document;
   try {
    var a=Pick(ui,"Chọn gần đầu duct nguồn còn trống");
    int sourcePortId=a.Id;var sourceId=new ElementId(a.Owner.Id.IntegerValue);var sourceOrigin=new XYZ(a.Origin.X,a.Origin.Y,a.Origin.Z);
    Connector b;List<XYZ> targets;
    try {
     var targetReference=PickTargetElement(ui,a);
     b=PickTargetConnector(ui,a,targetReference);
     targets=new List<XYZ>{b.Origin};
    } catch(Autodesk.Revit.Exceptions.OperationCanceledException) {
     // ESC at the element prompt switches to the existing point/air-terminal workflow.
     targets=PickTargets(ui,a.Origin,out b);
    }
     if(targets.Count==0) return Result.Cancelled;
    // Rolling back the temporary work plane invalidates old connector wrappers.
    a=Ports(doc.GetElement(sourceId)).FirstOrDefault(c=>c.Id==sourcePortId);
    if(a==null || a.IsConnected) throw new InvalidOperationException("Connector A không còn khả dụng.");
    using(var settings=new RouteOptions(new FilteredElementCollector(doc).OfClass(typeof(FlexDuctType)).Cast<FlexDuctType>(),b==null?a.Shape:b.Shape)) {
     bool terminalTarget=b!=null && b.Owner.Category!=null && b.Owner.Category.Id.IntegerValue==(int)BuiltInCategory.OST_DuctTerminal;
     if(terminalTarget && settings.ShowDialog()!=System.Windows.Forms.DialogResult.OK) return Result.Cancelled;
     var flexTypeId=settings.FlexType==null?null:new ElementId(settings.FlexType.Id.IntegerValue);
     if(b!=null && (a.Owner.Id==b.Owner.Id || a.DuctSystemType!=b.DuctSystemType)) throw new InvalidOperationException("Hai đầu phải khác element và cùng loại hệ thống HVAC.");
     if(settings.UseFlex && (b==null || settings.FlexType==null || settings.FlexType.Shape!=b.Shape)) throw new InvalidOperationException("Thiếu Flex Duct Type cùng tiết diện với connector miệng gió.");
     var terminalFootprint=settings.UseFlex?TerminalFootprint(b.Owner):null;
     var source=a.Owner as Duct;
     var sourceCurve=source==null?null:((LocationCurve)source.Location).Curve;
     var sourceFixedEnd=sourceCurve==null?null:new[]{sourceCurve.GetEndPoint(0),sourceCurve.GetEndPoint(1)}.OrderByDescending(p=>p.DistanceTo(sourceOrigin)).First();
     if(source==null && !RouteGeometry.LevelOrVertical(Direction(a))) throw new InvalidOperationException("Connector A bị nghiêng. Hãy đặt fitting chuyển hướng trước khi chạy tuyến ống cứng.");
     var type=source!=null?(DuctType)doc.GetElement(source.GetTypeId()):new FilteredElementCollector(doc).OfClass(typeof(DuctType)).Cast<DuctType>().FirstOrDefault(t=>t.Shape==a.Shape);
     var system=source!=null?doc.GetElement(source.get_Parameter(BuiltInParameter.RBS_DUCT_SYSTEM_TYPE_PARAM).AsElementId()) as MechanicalSystemType:null;
     if(system==null) system=new FilteredElementCollector(doc).OfClass(typeof(MechanicalSystemType)).Cast<MechanicalSystemType>().FirstOrDefault(t=>t.SystemClassification.ToString()==a.DuctSystemType.ToString());
     var level=new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().OrderBy(l=>Math.Abs(l.Elevation-a.Origin.Z)).FirstOrDefault();
     if(type==null || system==null || level==null) throw new InvalidOperationException("Thiếu duct type, system type hoặc level phù hợp.");
     var originalSource=new PortKey(a);var originalTarget=b==null?null:new PortKey(b);
     var routeAxis=RouteGeometry.HorizontalAxis(Direction(a));
     var typeId=type.Id;var systemId=system.Id;var levelId=level.Id;
     Exception lastFittingError=null;
     for(int attempt=0;attempt<4;attempt++) {
      a=originalSource.Resolve(doc);b=originalTarget==null?null:originalTarget.Resolve(doc);
      source=a.Owner as Duct;
      type=(DuctType)doc.GetElement(typeId);system=(MechanicalSystemType)doc.GetElement(systemId);level=(Level)doc.GetElement(levelId);
      try {
     double lead=Math.Max(1,2*Math.Max(Size(a),b==null?0:Size(b)))*new[]{1.0,1.5,2.0,3.0}[attempt];
     var clashes=ClashModel.Read(doc,a.Owner.Id,b==null?null:b.Owner.Id);
     var obstacles=clashes.Expanded(
      Math.Max(HorizontalEnvelope(a),b==null?0:HorizontalEnvelope(b))+settings.Clearance,
      Math.Max(VerticalEnvelope(a),b==null?0:VerticalEnvelope(b))+settings.Clearance);
     var route=new List<XYZ>{a.Origin};var heading=Direction(a);
     XYZ flexStart=null;
     for(int i=0;i<targets.Count;i++) {
      bool terminalFlex=settings.UseFlex && i==targets.Count-1;
      XYZ endDirection=!settings.UseFlex && i==targets.Count-1 && b!=null?Direction(b):null;
      var end=terminalFlex?new XYZ(b.Origin.X,b.Origin.Y,route.Last().Z):targets[i];
      var leg=RouteGeometry.PlanAligned(route.Last(),heading,i==0 && source==null,end,endDirection,lead,obstacles,settings.MaxOffset,routeAxis);
      if(terminalFlex) {leg=RouteGeometry.StopAtTerminalEdge(leg,terminalFootprint);flexStart=leg.Last();}
      route.AddRange(leg.Skip(1));heading=(route.Last()-route[route.Count-2]).Normalize();
     }
     List<XYZ> rigid=route,flex=null;
     rigid=RouteGeometry.Clean(rigid);
     if(settings.UseFlex) flex=RouteGeometry.FlexFromPickedPoint(rigid,flexStart,b.Origin);
     using(var tx=new Transaction(doc,"Duct A to B")) {
      tx.Start();
      var failures=new RouteFailures();tx.SetFailureHandlingOptions(tx.GetFailureHandlingOptions().SetFailuresPreprocessor(failures).SetClearAfterRollback(true));
      try {
       var before=new HashSet<int>(new FilteredElementCollector(doc).WhereElementIsNotElementType().ToElementIds().Select(id=>id.IntegerValue));
       var changed=new List<Duct>();
       var sourceAxis=new DuctAxis(source);
       var destination=b==null?null:new PortKey(b);
       a=CreateRigid(doc,a,rigid,source,type,system,level,changed,flex==null?b:null);
       if(destination!=null) b=destination.Resolve(doc);
       if(flex!=null) {
        // Flex starts on the rigid duct itself: no intermediate round/rectangular duct.
        var flexInput=new PortKey(a);
        if(a.Origin.DistanceTo(flexStart)>1/304.8) throw new FittingRouteException("Fitting đã dịch đầu duct khỏi mép miệng gió. Cần thêm chỗ lắp fitting trước mép này.");
        flex[0]=a.Origin;
        var f=FlexDuct.Create(doc,system.Id,flexTypeId,level.Id,Direction(a),-Direction(b),flex);
        var flexId=f.Id;
        SetSize(f,b);doc.Regenerate();
        a=flexInput.Resolve(doc);
        // Use the rigid duct as connector1 so its routing preferences select any transition.
        Join(doc,a,Near(doc.GetElement(flexId),a.Origin),"duct → flex");
        b=destination.Resolve(doc);Join(doc,Near(doc.GetElement(flexId),b.Origin),b,"B");
       } else if(b!=null) Join(doc,a,b,"B");
       doc.Regenerate();
       sourceAxis.Verify(doc,"kết thúc tuyến");
       foreach(var duct in changed) {
        var curve=((LocationCurve)duct.Location).Curve;
         if(!RouteGeometry.IsOrthogonalOr45(curve.GetEndPoint(1)-curve.GetEndPoint(0))) throw new InvalidOperationException("Fitting làm ống cứng có góc khác 45°/90°; đã hủy tuyến.");
       }
       if(destination!=null && !destination.Resolve(doc).IsConnected) throw new InvalidOperationException("Connector B chưa được nối.");
       var created=new FilteredElementCollector(doc).WhereElementIsNotElementType().Where(e=>!before.Contains(e.Id.IntegerValue) && (e is MEPCurve || e is FamilyInstance)).ToList();
       clashes.Verify(created,settings.Clearance);
       foreach(var duct in changed) {
        var curve=((LocationCurve)duct.Location).Curve;
        var start=duct.Id==sourceId?sourceOrigin:curve.GetEndPoint(0);
        var end=duct.Id==sourceId?new[]{curve.GetEndPoint(0),curve.GetEndPoint(1)}.OrderByDescending(p=>p.DistanceTo(sourceFixedEnd)).First():curve.GetEndPoint(1);
        if(obstacles.Any(o=>o.Hits(start,end))) throw new InvalidOperationException("Ống cứng sau khi lắp fitting chưa đủ khoảng hở; đã hủy tuyến.");
       }
       if(tx.Commit()!=TransactionStatus.Committed) throw new FittingRouteException("Revit không chấp nhận tuyến. "+failures.Message);
      } catch {if(tx.GetStatus()==TransactionStatus.Started) tx.RollBack();throw;}
     }
      break;
      } catch(FittingRouteException ex) {
       lastFittingError=ex;
       if(attempt==3) throw new InvalidOperationException("Đã thử 4 phương án chừa chỗ fitting nhưng chưa tạo được tuyến. Các thay đổi đã hoàn tác.\n"+ex.Message,ex);
      } catch(InvalidOperationException ex) {
       if(attempt==0 || lastFittingError==null) throw;
       if(attempt==3) throw new InvalidOperationException("Không đủ không gian để tăng chiều dài lắp fitting mà vẫn đi qua các điểm đã chọn.\n"+lastFittingError.Message+"\n"+ex.Message,ex);
      }
     }
    }
    return Result.Succeeded;
   } catch(Autodesk.Revit.Exceptions.OperationCanceledException) {return Result.Cancelled;}
   catch(System.OperationCanceledException) {return Result.Cancelled;}
   catch(Exception ex) {message=ex.Message;TaskDialog.Show("Duct A to B",ex.Message);return Result.Failed;}
  }

  static List<XYZ> PickTargets(UIDocument ui,XYZ origin,out Connector b) {
   b=null;var points=new List<XYZ>();
   if(ui.ActiveView is View3D && ((View3D)ui.ActiveView).IsPerspective) throw new InvalidOperationException("Hãy dùng mặt bằng hoặc 3D orthographic để pick tuyến.");
   if(Math.Abs(ui.ActiveView.ViewDirection.Z)<1e-6) throw new InvalidOperationException("Hãy dùng mặt bằng hoặc 3D nhìn từ trên để pick trên mặt phẳng ngang.");
   using(var group=new TransactionGroup(ui.Document,"Chọn điểm trên work plane tạm")) {
    group.Start();
    try {
     ChoosePlane(ui,origin);
     while(true) {
      try {
       var picked=ui.Selection.PickPoint(ObjectSnapTypes.Endpoints|ObjectSnapTypes.Nearest|ObjectSnapTypes.Intersections|ObjectSnapTypes.Centers,
        "Pick điểm tiếp theo; click miệng gió để nối; ESC để tạo tuyến qua các điểm đã chọn");
       b=TerminalAt(ui,picked);
       if(b!=null) {
        if(points.Count==0 || points.Last().DistanceTo(b.Origin)>RouteGeometry.Epsilon) points.Add(b.Origin);
        return points;
       }
       var p=new XYZ(picked.X,picked.Y,origin.Z);
       if(p.DistanceTo(points.Count==0?origin:points.Last())>RouteGeometry.Epsilon) points.Add(p);
      } catch(Autodesk.Revit.Exceptions.OperationCanceledException) {return points;}
     }
    } finally {
     int portId=b==null?-1:b.Id;var id=b==null?null:new ElementId(b.Owner.Id.IntegerValue);
     group.RollBack();
     if(id!=null) {b=Ports(ui.Document.GetElement(id)).FirstOrDefault(c=>c.Id==portId);if(b==null) throw new InvalidOperationException("Không tìm lại được connector B.");}
    }
   }
  }
  static List<XYZ> TerminalFootprint(Element terminal) {
   var vertices=new List<XYZ>();
   CollectVertices(terminal.get_Geometry(new Options{DetailLevel=ViewDetailLevel.Fine}),vertices);
   var hull=RouteGeometry.FootprintHull(vertices);
   if(hull.Count>=3) return hull;
   var box=terminal.get_BoundingBox(null);
   if(box==null) throw new InvalidOperationException("Không đọc được mép hình học của miệng gió.");
   foreach(double x in new[]{box.Min.X,box.Max.X}) foreach(double y in new[]{box.Min.Y,box.Max.Y}) foreach(double z in new[]{box.Min.Z,box.Max.Z}) vertices.Add(box.Transform.OfPoint(new XYZ(x,y,z)));
   hull=RouteGeometry.FootprintHull(vertices);
   if(hull.Count<3) throw new InvalidOperationException("Hình chiếu miệng gió không đủ để xác định mép.");
   return hull;
  }
  static void CollectVertices(GeometryElement geometry,List<XYZ> vertices) {
   if(geometry==null) return;
   foreach(var item in geometry) {
    var instance=item as GeometryInstance;if(instance!=null) CollectVertices(instance.GetInstanceGeometry(),vertices);
    var solid=item as Solid;
    if(solid!=null) foreach(Face face in solid.Faces) vertices.AddRange(face.Triangulate().Vertices);
    var mesh=item as Mesh;if(mesh!=null) vertices.AddRange(mesh.Vertices);
   }
  }
  static void ChoosePlane(UIDocument ui,XYZ anchor) {
   var plane=Plane.CreateByNormalAndOrigin(XYZ.BasisZ,anchor);
   using(var tx=new Transaction(ui.Document,"Work plane tạm")) {tx.Start();ui.ActiveView.SketchPlane=SketchPlane.Create(ui.Document,plane);tx.Commit();}
  }
  sealed class SourceFilter : ISelectionFilter {
   public bool AllowElement(Element e) {return e is Duct && Ports(e).Any(c=>c.Domain==Domain.DomainHvac && !c.IsConnected);}
   public bool AllowReference(Reference r,XYZ p) {return false;}
  }
  sealed class TargetConnectorFilter : ISelectionFilter {
   readonly ElementId sourceId;
   public TargetConnectorFilter(ElementId source) {sourceId=source;}
   public bool AllowElement(Element e) {
    return e!=null && e.Id!=sourceId && Ports(e).Any(c=>c.Domain==Domain.DomainHvac && !c.IsConnected &&
     (c.Shape==ConnectorProfileType.Round || c.Shape==ConnectorProfileType.Rectangular));
   }
   public bool AllowReference(Reference r,XYZ p) {return false;}
  }
  sealed class TerminalFilter : ISelectionFilter {
   readonly HashSet<int> ids;
   public TerminalFilter(IEnumerable<Element> elements) {ids=new HashSet<int>(elements.Select(e=>e.Id.IntegerValue));}
   public bool AllowElement(Element e) {return ids.Contains(e.Id.IntegerValue);}
   public bool AllowReference(Reference r,XYZ p) {return false;}
  }
  // PickPoint returns no element reference. Hit-test terminal geometry projected
  // into the active orthographic view; overlapping terminals require explicit selection.
  static Connector TerminalAt(UIDocument ui,XYZ point) {
   var view=ui.ActiveView;var right=view.RightDirection;var up=view.UpDirection;
   var hits=new List<Element>();
   foreach(var e in new FilteredElementCollector(ui.Document,view.Id).OfCategory(BuiltInCategory.OST_DuctTerminal).WhereElementIsNotElementType()) {
    if(e.IsHidden(view)) continue;
    var box=e.get_BoundingBox(view);if(box==null) continue;
    var corners=new List<XYZ>();
    foreach(double x in new[]{box.Min.X,box.Max.X}) foreach(double y in new[]{box.Min.Y,box.Max.Y}) foreach(double z in new[]{box.Min.Z,box.Max.Z}) corners.Add(box.Transform.OfPoint(new XYZ(x,y,z)));
    double px=point.DotProduct(right),py=point.DotProduct(up);
    if(px<corners.Min(p=>p.DotProduct(right))-1e-6 || px>corners.Max(p=>p.DotProduct(right))+1e-6 || py<corners.Min(p=>p.DotProduct(up))-1e-6 || py>corners.Max(p=>p.DotProduct(up))+1e-6) continue;
    hits.Add(e);
   }
   if(hits.Count==0) return null;
   var precise=hits.Where(e=>GeometryHit(e.get_Geometry(new Options{View=view}),point,right,up)).ToList();
   Element terminal;XYZ clicked=point;
   if(precise.Count==1) terminal=precise[0];
   else {
    // Overlap or symbolic-only families: resolve with native selection rather than guessing.
    var reference=ui.Selection.PickObject(ObjectType.Element,new TerminalFilter(precise.Count>0?precise:hits),"Chọn đúng miệng gió để kết thúc tuyến; ESC để tạo tới điểm trước");
    terminal=ui.Document.GetElement(reference);clicked=reference.GlobalPoint;
   }
   var candidates=Ports(terminal).Where(c=>c.Domain==Domain.DomainHvac && !c.IsConnected && (c.Shape==ConnectorProfileType.Round || c.Shape==ConnectorProfileType.Rectangular)).ToList();
   if(candidates.Count==0) throw new InvalidOperationException("Miệng gió "+terminal.Id+" không có connector HVAC tròn/chữ nhật còn trống.");
   return candidates.OrderBy(c=>Math.Pow((c.Origin-clicked).DotProduct(right),2)+Math.Pow((c.Origin-clicked).DotProduct(up),2)).First();
  }
  static bool GeometryHit(GeometryElement geometry,XYZ point,XYZ right,XYZ up) {
   if(geometry==null) return false;
   foreach(var item in geometry) {
    var instance=item as GeometryInstance;
    if(instance!=null && GeometryHit(instance.GetInstanceGeometry(),point,right,up)) return true;
    var solid=item as Solid;
    if(solid!=null) foreach(Face face in solid.Faces) if(MeshHit(face.Triangulate(),point,right,up)) return true;
    var mesh=item as Mesh;if(mesh!=null && MeshHit(mesh,point,right,up)) return true;
   }
   return false;
  }
  static bool MeshHit(Mesh mesh,XYZ point,XYZ right,XYZ up) {
   Func<XYZ,XYZ> project=p=>new XYZ((p-point).DotProduct(right),(p-point).DotProduct(up),0);
   for(int i=0;i<mesh.NumTriangles;i++) {
    var t=mesh.get_Triangle(i);
    if(RouteGeometry.ContainsOrigin2D(project(t.get_Vertex(0)),project(t.get_Vertex(1)),project(t.get_Vertex(2)))) return true;
   }
   return false;
  }

  static Connector CreateRigid(Document doc,Connector a,List<XYZ> points,Duct source,DuctType type,MechanicalSystemType system,Level level,List<Duct> changed,Connector target) {
   var p=new List<XYZ>(points);if(p.Count<2) return a;
   var sourceKey=new PortKey(a);var targetKey=target==null?null:new PortKey(target);
   if(source!=null && (p[1]-p[0]).Normalize().DotProduct(Direction(a))>1-1e-8) {
    var location=source.Location as LocationCurve;var line=location==null?null:location.Curve as Line;
    if(line==null) throw new InvalidOperationException("Duct nguồn không phải đoạn thẳng.");
    bool atStart=line.GetEndPoint(0).DistanceTo(a.Origin)<line.GetEndPoint(1).DistanceTo(a.Origin);
    location.Curve=atStart?Line.CreateBound(p[1],line.GetEndPoint(1)):Line.CreateBound(line.GetEndPoint(0),p[1]);
    doc.Regenerate();a=Near(source,p[1]);p.RemoveAt(0);changed.Add(source);
   }
   var ducts=new List<Duct>();
   for(int i=1;i<p.Count;i++) {var duct=Duct.Create(doc,system.Id,type.Id,level.Id,p[i-1],p[i]);SetSize(duct,a);ducts.Add(duct);changed.Add(duct);}
   doc.Regenerate();a=sourceKey.Resolve(doc);if(targetKey!=null) target=targetKey.Resolve(doc);if(ducts.Count==0) return a;
   if(a.Shape==ConnectorProfileType.Rectangular && Opposed(Near(ducts[0],a.Origin),a)) Align(doc,ducts[0],a);
   a=sourceKey.Resolve(doc);if(targetKey!=null) target=targetKey.Resolve(doc);
   if(target!=null && a.Shape==ConnectorProfileType.Rectangular && target.Shape==ConnectorProfileType.Rectangular && Opposed(Near(ducts.Last(),target.Origin),target)) {
    bool fixedAtA=ducts.Count==1 && Opposed(Near(ducts[0],a.Origin),a);
    if(fixedAtA && Math.Abs(Near(ducts[0],target.Origin).CoordinateSystem.BasisX.Normalize().DotProduct(target.CoordinateSystem.BasisX.Normalize()))<.999999) throw new InvalidOperationException("Hai đầu chữ nhật bị xoắn tiết diện; cần fitting xoắn phù hợp.");
    if(!fixedAtA) Align(doc,ducts.Last(),target);
   }
   // Capture exact end IDs before the first elbow trims any neighboring duct.
   var starts=ducts.Select((d,i)=>new PortKey(Near(d,p[i]))).ToList();
   var ends=ducts.Select((d,i)=>new PortKey(Near(d,p[i+1]))).ToList();
   // Anchor the route on the existing duct before fitting subsequent corners.
   Join(doc,starts[0].Resolve(doc),sourceKey.Resolve(doc),"A");
   for(int i=1;i<ducts.Count;i++) Join(doc,ends[i-1].Resolve(doc),starts[i].Resolve(doc),"góc "+i);
   return ends.Last().Resolve(doc);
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
   var ductKey=new PortKey(duct);var targetKey=new PortKey(target);
   int targetId=targetKey.OwnerId;
   string stage="kiểm tra đầu nối";
   double angle=180-Direction(duct).AngleTo(Direction(target))*180/Math.PI;
   double gap=duct.Origin.DistanceTo(target.Origin)*304.8;
   var axes=new[]{new DuctAxis(duct.Owner as Duct),new DuctAxis(target.Owner as Duct)};
   try {
    FamilyInstance fitting=null;
    if(!Opposed(duct,target)) {
     if(!SameProfile(duct,target)) throw new InvalidOperationException("Đổi hướng và đổi tiết diện cùng lúc cần đoạn tiếp cận cho transition.");
     stage="tạo elbow";fitting=doc.Create.NewElbowFitting(duct,target);
    } else if(SameProfile(duct,target)) {
     if(duct.Shape==ConnectorProfileType.Rectangular && Math.Abs(duct.CoordinateSystem.BasisX.Normalize().DotProduct(target.CoordinateSystem.BasisX.Normalize()))<.999999) throw new InvalidOperationException("Hướng xoay tiết diện chữ nhật không khớp.");
     stage="kết nối trực tiếp";duct.ConnectTo(target);
    } else {stage="tạo transition";fitting=doc.Create.NewTransitionFitting(duct,target);}
    int fittingId=fitting==null?-1:fitting.Id.IntegerValue;
    stage="regenerate sau fitting";
    doc.Regenerate();
    stage="kiểm tra chiều dài và chiều duct sau fitting";
    foreach(var axis in axes) axis.Verify(doc,label);
    stage="đọc lại connector và kiểm tra kết nối";
    duct=ductKey.Resolve(doc);target=targetKey.Resolve(doc);
    fitting=fittingId<0?null:doc.GetElement(new ElementId(fittingId)) as FamilyInstance;
    if(fittingId>=0 && fitting==null) throw new InvalidOperationException("Fitting "+fittingId+" đã bị Revit xóa hoặc hoàn tác.");
    if(fitting==null) {
     bool connected=duct.IsConnectedTo(target) || duct.AllRefs.Cast<Connector>()
      .Where(c=>c.Owner is FamilyInstance).Any(c=>Ports(c.Owner).Any(port=>port.IsConnectedTo(target)));
     if(!connected) throw new InvalidOperationException("Kết nối trực tiếp chưa thành công.");
    }
    else if(!Ports(fitting).Any(c=>c.IsConnectedTo(duct)) || !Ports(fitting).Any(c=>c.IsConnectedTo(target))) throw new InvalidOperationException("Fitting chưa nối đủ hai đầu.");
   } catch(Autodesk.Revit.Exceptions.RegenerationFailedException) {throw;}
   catch(Exception ex) {throw new FittingRouteException("Không nối được "+label+" ("+ductKey.OwnerId+":"+ductKey.PortId+" → "+targetId+":"+targetKey.PortId+").\nBước: "+stage+"; góc "+angle.ToString("0.##")+"°; khoảng cách "+gap.ToString("0.##")+" mm.\n"+ex.Message,ex);}
  }
  sealed class RouteFailures : IFailuresPreprocessor {
   public string Message="";
   public FailureProcessingResult PreprocessFailures(FailuresAccessor accessor) {
    var errors=accessor.GetFailureMessages().Where(f=>f.GetSeverity()==FailureSeverity.Error).ToList();
    if(errors.Count==0) return FailureProcessingResult.Continue;
    Message=string.Join("; ",errors.Select(f=>f.GetDescriptionText()+" [elements: "+string.Join(", ",f.GetFailingElementIds().Select(id=>id.IntegerValue))+"]"));return FailureProcessingResult.ProceedWithRollBack;
   }
  }
 }
}



