using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Autodesk.Revit.DB;
using WinFormsForm = System.Windows.Forms.Form;
using DrawingPoint = System.Drawing.Point;

namespace MEP_A_to_B {
 internal sealed class ConnectorPickerForm : WinFormsForm {
  sealed class ConnectorChoice {
   public Connector Connector {get;private set;}
   public string Label {get;private set;}
   public ConnectorChoice(Connector connector) {
    Connector=connector;
    var p=connector.Origin;
    string profile=connector.Shape==ConnectorProfileType.Round
     ? "Tròn Ø"+(connector.Radius*2*304.8).ToString("0.#")+" mm"
     : "Chữ nhật "+(connector.Width*304.8).ToString("0.#")+" × "+(connector.Height*304.8).ToString("0.#")+" mm";
    Label=profile+"  |  XYZ "+(p.X*304.8).ToString("0")+", "+(p.Y*304.8).ToString("0")+", "+(p.Z*304.8).ToString("0")+" mm  |  Connector "+connector.Id;
   }
   public override string ToString() {return Label;}
  }

  readonly ListBox choices;
  public Connector SelectedConnector {get;private set;}

  public ConnectorPickerForm(IEnumerable<Connector> connectors) {
   Text="Chọn connector đích";
   ClientSize=new Size(680,300);
   StartPosition=FormStartPosition.CenterScreen;
   FormBorderStyle=FormBorderStyle.FixedDialog;
   MaximizeBox=false;
   MinimizeBox=false;
   ShowInTaskbar=false;

   var instruction=new Label {
    Text="Element B có nhiều connector HVAC còn trống. Chọn connector cần nối:",
    AutoSize=false,
    Location=new DrawingPoint(14,14),
    Size=new Size(650,28)
   };
   choices=new ListBox {
    Location=new DrawingPoint(14,48),
    Size=new Size(650,190),
    IntegralHeight=false,
    HorizontalScrollbar=true
   };
   foreach(var connector in connectors.OrderBy(c=>c.Id)) choices.Items.Add(new ConnectorChoice(connector));
   if(choices.Items.Count>0) choices.SelectedIndex=0;

   var ok=new Button {Text="Nối connector này",Location=new DrawingPoint(424,252),Size=new Size(145,32)};
   var cancel=new Button {Text="Hủy",Location=new DrawingPoint(579,252),Size=new Size(85,32),DialogResult=DialogResult.Cancel};
   ok.Click+=(sender,args)=> {
    var selected=choices.SelectedItem as ConnectorChoice;
    if(selected==null) return;
    SelectedConnector=selected.Connector;
    DialogResult=DialogResult.OK;
    Close();
   };
   Controls.Add(instruction);
   Controls.Add(choices);
   Controls.Add(ok);
   Controls.Add(cancel);
   AcceptButton=ok;
   CancelButton=cancel;
  }
 }
}
