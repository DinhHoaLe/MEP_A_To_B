using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;

namespace MEP_A_to_B {
 internal sealed class ClashModel {
  readonly List<RouteBox> boxes=new List<RouteBox>();
  public int UnloadedLinks {get;private set;}
  public IList<RouteBox> Expanded(double margin) {return boxes.Select(b=>b.Expanded(margin)).ToList();}
  public IList<RouteBox> Expanded(double horizontalMargin,double verticalMargin) {return boxes.Select(b=>b.Expanded(horizontalMargin,verticalMargin)).ToList();}
  public static ClashModel Read(Document doc,ElementId source,ElementId target) {
   var model=new ClashModel();
   model.ReadDocument(doc,Transform.Identity,new HashSet<int>{source.IntegerValue,target==null?-1:target.IntegerValue},new HashSet<Document>(),"");
   return model;
  }
  void ReadDocument(Document doc,Transform transform,HashSet<int> excluded,HashSet<Document> ancestors,string prefix) {
   if(!ancestors.Add(doc)) return;
   foreach(var element in new FilteredElementCollector(doc).WhereElementIsNotElementType()) {
    if(excluded.Contains(element.Id.IntegerValue) || element.ViewSpecific) continue;
    var link=element as RevitLinkInstance;
    if(link!=null) {
     var linked=link.GetLinkDocument();if(linked==null) {UnloadedLinks++;continue;}
     ReadDocument(linked,transform.Multiply(link.GetTotalTransform()),new HashSet<int>(),ancestors,prefix+link.Name+" / ");continue;
    }
    if(element.Category==null || element.Category.CategoryType!=CategoryType.Model) continue;
    // Spaces, rooms, zones and analytical containers are not physical obstacles.
    if(element is SpatialElement) continue;
    var insulation=element as InsulationLiningBase;
    if(insulation!=null && excluded.Contains(insulation.HostElementId.IntegerValue)) continue;
    var bb=element.get_BoundingBox(null);if(bb==null) continue;
    var geometry=element.get_Geometry(new Options {DetailLevel=ViewDetailLevel.Fine});
    if(geometry==null || !Solids(geometry).Any()) continue;
    boxes.Add(WorldBox(bb,transform,prefix+element.Id.IntegerValue));
   }
   ancestors.Remove(doc);
  }
  internal static RouteBox WorldBox(BoundingBoxXYZ box,Transform outer,string label) {
   var t=outer.Multiply(box.Transform);var points=new List<XYZ>();
   foreach(double x in new[]{box.Min.X,box.Max.X}) foreach(double y in new[]{box.Min.Y,box.Max.Y}) foreach(double z in new[]{box.Min.Z,box.Max.Z}) points.Add(t.OfPoint(new XYZ(x,y,z)));
   return new RouteBox(new XYZ(points.Min(p=>p.X),points.Min(p=>p.Y),points.Min(p=>p.Z)),new XYZ(points.Max(p=>p.X),points.Max(p=>p.Y),points.Max(p=>p.Z)),label);
  }
  static IEnumerable<Solid> Solids(GeometryElement geometry) {
   foreach(var item in geometry) {
    var solid=item as Solid;if(solid!=null && solid.Volume>1e-9) yield return solid;
    var instance=item as GeometryInstance;
    if(instance!=null) foreach(var nested in Solids(instance.GetInstanceGeometry())) yield return nested;
   }
  }
  static Solid BoxSolid(RouteBox box) {
   var a=box.Min;var b=box.Max;
   var points=new[]{a,new XYZ(b.X,a.Y,a.Z),new XYZ(b.X,b.Y,a.Z),new XYZ(a.X,b.Y,a.Z)};
   var loop=new CurveLoop();for(int i=0;i<4;i++) loop.Append(Line.CreateBound(points[i],points[(i+1)%4]));
   return GeometryCreationUtilities.CreateExtrusionGeometry(new[]{loop},XYZ.BasisZ,b.Z-a.Z);
  }
  static bool Overlaps(RouteBox a,RouteBox b) {
   return a.Min.X<=b.Max.X && a.Max.X>=b.Min.X && a.Min.Y<=b.Max.Y && a.Max.Y>=b.Min.Y && a.Min.Z<=b.Max.Z && a.Max.Z>=b.Min.Z;
  }
  // Recheck actual regenerated ducts/flex/fittings: flex splines and fitting bodies can leave the planned centerline.
  public void Verify(IEnumerable<Element> created,double clearance) {
   var expanded=Expanded(clearance);
   foreach(var element in created) {
    var bb=element.get_BoundingBox(null);if(bb==null) throw new InvalidOperationException("Không đọc được hình học phần tử mới để kiểm tra clash.");
    var nearby=expanded.Where(o=>Overlaps(WorldBox(bb,Transform.Identity,"new"),o)).ToList();
    if(nearby.Count==0) continue;
    var geometry=element.get_Geometry(new Options {DetailLevel=ViewDetailLevel.Fine});
    var solids=geometry==null?new List<Solid>():Solids(geometry).ToList();
    if(solids.Count==0) throw new InvalidOperationException("Không kiểm tra được thể tích phần tử mới "+element.Id+"; đã hủy tuyến.");
    foreach(var obstacle in nearby) {
     var box=BoxSolid(obstacle);
     foreach(var solid in solids) {
      try {
       if(BooleanOperationsUtils.ExecuteBooleanOperation(solid,box,BooleanOperationsType.Intersect).Volume>1e-8)
        throw new InvalidOperationException("Ống/fitting/flex chạm vùng bảo vệ của vật cản "+obstacle.Label+". Hãy tăng khoảng hở hoặc đổi điểm dẫn đường; đã hủy tuyến.");
      } catch(Autodesk.Revit.Exceptions.InvalidOperationException ex) {
       throw new InvalidOperationException("Không xác minh được clash với "+obstacle.Label+"; đã hủy tuyến.",ex);
      }
     }
    }
   }
  }
 }
}
