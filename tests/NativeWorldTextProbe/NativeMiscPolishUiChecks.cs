using System.Collections;
using System.Linq;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static class NativeMiscPolishUiChecks
    {
        internal static void CaptureGeometry(object popup)
        {
            var buttons=((IEnumerable)Get(popup,"buttons")).Cast<object>().ToArray();var cells=((IEnumerable)Get(popup,"cells")).Cast<object>().ToArray();var panel=Get(popup,"Panel");
            Require(buttons.Length==8 && cells.Length==8,"capture preserves two columns and four rows");
            var close=Get(popup,"close");
            Require((float)Get(Get(popup,"title"),"Right")<(float)Get(close,"X") && (float)Get(close,"Bottom")<(float)Get(cells[0],"Y") &&
                (float)Get(close,"Right")<(float)Get(panel,"Right"),"the close hitbox clears both the title and the category grid");
            for(int i=0;i<8;i++)
            {
                var text=Get(buttons[i],"TextSize");var rect=cells[i];
                Require((float)Get(rect,"Width")>=(float)Get(text,"Width")+36,"capture longest label keeps symmetric side clearance");
                Require((float)Get(rect,"Height")>=(float)Get(text,"Height")+9.5f,"capture reserves the label inset and physical underline at half scale");
                if(i>=2)Require((float)Get(rect,"Y")>(float)Get(cells[i-2],"Y"),"capture category order retains four rows");
            }
            Require((float)Get(panel,"Bottom")-(float)Get(cells[7],"Bottom")<=12,"deleted capture notes leave no extra line height");
        }
    }
}
