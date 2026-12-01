using System;

namespace EnusDE.Signaltechnik {
    public sealed class EditorLayout {
        public WorkspaceBox Header, Tools, Diagram, Details, Footer, Catalogue;

        public static EditorLayout For(double width,double height,bool showDetails=true,bool showTools=true) {
            if(double.IsNaN(width)||double.IsInfinity(width)||double.IsNaN(height)||double.IsInfinity(height)||width<640||height<420)
                throw new ArgumentOutOfRangeException(nameof(width));
            double rail=showTools?60:0, details=showDetails?Math.Min(380,Math.Max(228,width*.27)):0;
            double diagramX=showTools?rail+24:12;
            double diagramWidth=width-diagramX-12-(showDetails?details+12:0);
            double catalogueWidth=Math.Min(650,width-40);
            return new EditorLayout {
                Header=new WorkspaceBox(12,10,width-24,50),
                Tools=new WorkspaceBox(12,72,rail,height-122),
                Diagram=new WorkspaceBox(diagramX,72,diagramWidth,height-122),
                Details=new WorkspaceBox(width-details-12,72,details,height-122),
                Footer=new WorkspaceBox(12,height-42,width-24,32),
                Catalogue=new WorkspaceBox((width-catalogueWidth)/2,72,catalogueWidth,height-122)
            };
        }

        public static (double Zoom,double CenterX,double CenterY) Fit(PanelDocument panel,double width,double height) {
            return Fit(panel,width,height,true);
        }

        public static (double Zoom,double CenterX,double CenterY) FitMaster(PanelDocument panel,double width,double height,PanelRegion focus=null) {
            if(focus==null)return Fit(panel,width,height,false);
            int left=focus.X+focus.Width,top=focus.Y+focus.Height,right=focus.X,bottom=focus.Y;
            foreach(var tile in panel.Tiles) {
                if(!focus.Contains(tile.X,tile.Y))continue;
                left=Math.Min(left,tile.X);top=Math.Min(top,tile.Y);
                right=Math.Max(right,tile.X+1);bottom=Math.Max(bottom,tile.Y+1);
            }
            return right>left&&bottom>top?FitBounds(width,height,left,top,right,bottom):
                (1,focus.X+.5,focus.Y+.5);
        }

        static (double Zoom,double CenterX,double CenterY) Fit(PanelDocument panel,double width,double height,bool includeAreas) {
            if(panel.Tiles.Count==0&&(!includeAreas||panel.Areas.Count==0))
                return (Math.Min(1,Math.Max(.65,Math.Min(width/480,height/336))),5,3.5);
            int left=panel.Columns,top=panel.Rows,right=0,bottom=0;
            foreach(var tile in panel.Tiles) {
                left=Math.Min(left,tile.X);top=Math.Min(top,tile.Y);
                right=Math.Max(right,tile.X+1);bottom=Math.Max(bottom,tile.Y+1);
            }
            if(includeAreas)foreach(var area in panel.Areas) {
                left=Math.Min(left,area.X);top=Math.Min(top,area.Y);
                right=Math.Max(right,area.X+area.Width);bottom=Math.Max(bottom,area.Y+area.Height);
            }
            return FitBounds(width,height,left,top,right,bottom);
        }

        static (double Zoom,double CenterX,double CenterY) FitBounds(double width,double height,int left,int top,int right,int bottom) {
            double zoom=Math.Min(1.25,Math.Max(.005,Math.Min(width/(PanelGeometry.CellWidth*(right-left+2)),height/(PanelGeometry.CellHeight*(bottom-top+2)))));
            return (zoom,(left+right)/2d,(top+bottom)/2d);
        }

        public static int GridStride(float cellSize)=>Math.Max(1,(int)Math.Ceiling(12/Math.Max(.01,cellSize)));
    }
}
