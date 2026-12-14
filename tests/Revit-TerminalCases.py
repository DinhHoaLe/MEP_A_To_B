from pyrevit.api import DB
import System
from System.Reflection import Assembly,BindingFlags
from System.Collections.Generic import List
asm=Assembly.Load(System.IO.File.ReadAllBytes(r'D:\2_Revit\6_Working\00. Revit_API\Project\MEP_A_To_B\bin\Release\MEP_A_to_B.dll'))
flags=BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic
cmd=asm.GetType('MEP_A_to_B.DuctRouteCommand');geo=asm.GetType('MEP_A_to_B.RouteGeometry')
def call(t,n,args):
 try:return t.GetMethod(n,flags).Invoke(None,System.Array[System.Object](args))
 except System.Exception as err:raise Exception(unicode(err.GetBaseException().Message).encode('ascii','backslashreplace'))
def near(e,p):return sorted(list(e.ConnectorManager.Connectors),key=lambda c:c.Origin.DistanceTo(p))[0]
result=[]
for name,terminal,useflex in [('rectangular_B',924343,False),('round_B',925971,False),('terminal_flex',925971,True),('waypoints_flex',925971,True)]:
 before=set(e.Id.IntegerValue for e in DB.FilteredElementCollector(doc).WhereElementIsNotElementType())
 group=DB.TransactionGroup(doc,name);group.Start()
 tx=DB.Transaction(doc,name);tx.Start()
 handler=System.Activator.CreateInstance(cmd.GetNestedType('RouteFailures',BindingFlags.NonPublic),True)
 tx.SetFailureHandlingOptions(tx.GetFailureHandlingOptions().SetFailuresPreprocessor(handler).SetClearAfterRollback(True))
 try:
  other=925971 if terminal==924343 else 924343
  DB.ElementTransformUtils.MoveElement(doc,DB.ElementId(other),DB.XYZ(100,0,0))
  doc.Regenerate()
  source=doc.GetElement(DB.ElementId(924304));a=[c for c in source.ConnectorManager.Connectors if not c.IsConnected][0]
  b=list(doc.GetElement(DB.ElementId(terminal)).MEPModel.ConnectorManager.Connectors)[0]
  boxes=System.Activator.CreateInstance(System.Type.GetType('System.Collections.Generic.List`1').MakeGenericType(asm.GetType('MEP_A_to_B.RouteBox')))
  clashType=asm.GetType('MEP_A_to_B.ClashModel')
  clash=call(clashType,'Read',[doc,source.Id,b.Owner.Id])
  margin=max(call(cmd,'RadiusEnvelope',[a]),call(cmd,'RadiusEnvelope',[b]))+50/304.8
  boxes=clashType.GetMethod('Expanded').Invoke(clash,System.Array[System.Object]([margin]))
  lead=max(1.0,2*max(call(cmd,'Size',[a]),call(cmd,'Size',[b])))
  origin=a.Origin;direction=a.CoordinateSystem.BasisZ.Normalize();waypoint=None
  route=List[DB.XYZ]();route.Add(origin)
  targets=[b.Origin]
  if name=='waypoints_flex':
   waypoint=origin+DB.XYZ(10,10,0);targets.insert(0,waypoint)
  for target in targets:
   td=b.CoordinateSystem.BasisZ if target==targets[-1] else None
   leg=call(geo,'Plan',[route[route.Count-1],direction,False,target,td,lead,boxes,1500/304.8])
   for p in list(leg)[1:]:route.Add(p)
   direction=(route[route.Count-1]-route[route.Count-2]).Normalize()
  rigid=route;flex=None;roundlength=max(300/304.8,b.Radius*4) if useflex else 0
  if useflex:
   args=System.Array[System.Object]([route,waypoint,roundlength,lead/2,None,None]);geo.GetMethod('TerminalFlex',flags).Invoke(None,args);rigid=args[4];flex=args[5]
  changed=List[DB.Mechanical.Duct]();system=doc.GetElement(source.get_Parameter(DB.BuiltInParameter.RBS_DUCT_SYSTEM_TYPE_PARAM).AsElementId());level=doc.GetElement(DB.ElementId(311))
  a=call(cmd,'CreateRigid',[doc,a,rigid,source,doc.GetElement(source.GetTypeId()),system,level,changed,None if useflex else b])
  if useflex:
   start=a.Origin;end=start+a.CoordinateSystem.BasisZ*roundlength
   rd=DB.Mechanical.Duct.Create(doc,system.Id,DB.ElementId(142428),level.Id,start,end);call(cmd,'SetSize',[rd,b]);doc.Regenerate()
   call(cmd,'Join',[doc,near(rd,start),a,'transition']);a=near(rd,end);flex[0]=a.Origin
   f=DB.Mechanical.FlexDuct.Create(doc,system.Id,DB.ElementId(142444),level.Id,a.CoordinateSystem.BasisZ,-b.CoordinateSystem.BasisZ,flex);call(cmd,'SetSize',[f,b]);doc.Regenerate()
   call(cmd,'Join',[doc,near(f,a.Origin),a,'flex start']);call(cmd,'Join',[doc,near(f,b.Origin),b,'B'])
  else:call(cmd,'Join',[doc,a,b,'B'])
  doc.Regenerate()
  created=List[DB.Element]([e for e in DB.FilteredElementCollector(doc).WhereElementIsNotElementType() if e.Id.IntegerValue not in before and (isinstance(e,DB.MEPCurve) or isinstance(e,DB.FamilyInstance))])
  clashType.GetMethod('Verify').Invoke(clash,System.Array[System.Object]([created,50/304.8]))
  connected=b.IsConnected
  status=tx.Commit()
  result.append({'case':name,'status':'PASS' if status==DB.TransactionStatus.Committed else 'FAIL','commit':str(status),'B_connected':connected})
 except Exception as ex:
  result.append({'case':name,'status':'FAIL','error':ex.ToString() if hasattr(ex,'ToString') else unicode(ex)})
 finally:
  if tx.GetStatus()==DB.TransactionStatus.Started:tx.RollBack()
  group.RollBack()

