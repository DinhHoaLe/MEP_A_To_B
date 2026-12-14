from pyrevit.api import DB
import System
from System.Reflection import Assembly, BindingFlags
from System.Collections.Generic import List
asm=Assembly.Load(System.IO.File.ReadAllBytes(r'D:\2_Revit\6_Working\00. Revit_API\Project\MEP_A_To_B\bin\Release\MEP_A_to_B.dll'))
cmd=asm.GetType('MEP_A_to_B.DuctRouteCommand')
geo=asm.GetType('MEP_A_to_B.RouteGeometry')
flags=BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic
def call(t,n,args):
 try:return t.GetMethod(n,flags).Invoke(None,System.Array[System.Object](args))
 except System.Exception as ex:raise Exception(unicode(ex.GetBaseException().Message).encode('ascii','backslashreplace'))
result=[]
for name,delta in [('beam_up',(20,0,0)),('beam_down',(20,0,0)),('blocked',(20,0,0)),('multiple_beams',(25,0,0))]:
 tx=DB.Transaction(doc,'Test '+name);tx.Start()
 try:
  source=doc.GetElement(DB.ElementId(924304));a=[c for c in source.ConnectorManager.Connectors if not c.IsConnected][0]
  origin=a.Origin;direction=a.CoordinateSystem.BasisZ.Normalize()
  end=origin+DB.XYZ(*delta)
  boxes=System.Activator.CreateInstance(System.Type.GetType('System.Collections.Generic.List`1').MakeGenericType(asm.GetType('MEP_A_to_B.RouteBox')))
  bt=asm.GetType('MEP_A_to_B.RouteBox')
  def box(lo,hi,label):
   args=System.Array[System.Object]([origin+DB.XYZ(*lo),origin+DB.XYZ(*hi),label])
   boxes.GetType().GetMethod('Add').Invoke(boxes,System.Array[System.Object]([System.Activator.CreateInstance(bt,args)]))
  box((8,-100,-1),(12,100,2),'beam')
  if name in ['beam_up','blocked']:box((0,-100,-10),(25,100,-0.5),'floor')
  if name=='blocked':box((0,-100,0.5),(25,100,10),'ceiling')
  if name=='multiple_beams':box((15,-100,-2),(18,100,1),'beam2')
  lead=max(1.0,2*call(cmd,'Size',[a]))
  route=call(geo,'Plan',[origin,direction,False,end,None,lead,boxes,1500/304.8])
  changed=List[DB.Mechanical.Duct]()
  system=doc.GetElement(source.get_Parameter(DB.BuiltInParameter.RBS_DUCT_SYSTEM_TYPE_PARAM).AsElementId())
  output=call(cmd,'CreateRigid',[doc,a,route,source,doc.GetElement(source.GetTypeId()),system,doc.GetElement(DB.ElementId(311)),changed,None])
  doc.Regenerate()
  result.append({'case':name,'status':'PASS','segments':changed.Count,'end_error':output.Origin.DistanceTo(end)})
 except Exception as ex:
  result.append({'case':name,'status':'FAIL','error':str(ex.InnerException if hasattr(ex,'InnerException') and ex.InnerException else ex)})
 finally:
  tx.RollBack()

