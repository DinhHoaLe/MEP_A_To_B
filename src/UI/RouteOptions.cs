using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
namespace MEP_A_to_B {
 internal sealed class RouteOptions : System.Windows.Forms.Form {
  public bool UseFlex {get;private set;}
  public double Clearance {get {return 50/304.8;}}
  public double MaxOffset {get {return 1500/304.8;}}
  public double FlexLength {get {return 1500/304.8;}}
  public FlexDuctType FlexType {get;private set;}
  public RouteOptions(IEnumerable<FlexDuctType> types,ConnectorProfileType shape) {
   FlexType=types.Where(t=>t.Shape==shape).OrderBy(t=>t.Name).FirstOrDefault();
   Text="Kết nối tới miệng gió";ClientSize=new Size(420,130);
   StartPosition=FormStartPosition.CenterScreen;FormBorderStyle=FormBorderStyle.FixedDialog;
   MaximizeBox=false;MinimizeBox=false;
   var rigid=new Button {Text="ỐNG CỨNG",Location=new System.Drawing.Point(20,25),Size=new Size(180,80)};
   var flex=new Button {Text="FLEX",Location=new System.Drawing.Point(220,25),Size=new Size(180,80)};
   rigid.Click+=(s,e)=>{UseFlex=false;DialogResult=DialogResult.OK;Close();};
   flex.Enabled=FlexType!=null;
   if(FlexType==null) flex.Text="FLEX\nChưa có type "+(shape==ConnectorProfileType.Rectangular?"chữ nhật":"tròn");
   flex.Click+=(s,e)=>{UseFlex=true;DialogResult=DialogResult.OK;Close();};
   Controls.Add(rigid);Controls.Add(flex);
  }
 }
}

