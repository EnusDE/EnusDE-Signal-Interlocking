using System;
using System.Collections.Generic;
using System.Linq;

namespace EnusDE.Signaltechnik {
    public sealed partial class SignalRuntime {
        readonly Dictionary<(int X,int Y),int> rearDots=new Dictionary<(int,int),int>();
        readonly Dictionary<string,PanelTile[]> rearCircuitPaths=new Dictionary<string,PanelTile[]>();
        ILookup<string,PanelTile> rearSections;
        ILookup<string,TrackBlock> rearCircuits;
        PanelDocument rearDrawing;
        long rearConfiguration=-1;

        void ReadRearDots() {
            rearDots.Clear();
            if(panel==null||desks==null||editingWorkspace)return;
            var runs=VisibleRuns.Where(r=>r.Entered&&r.Rear?.Valid==true).ToArray();
            if(runs.Length==0)return;
            long configuration=Entry.Shared?.ConfigurationVersion??-1;
            if(rearDrawing!=panel||rearConfiguration!=configuration) {
                rearDrawing=panel;rearConfiguration=configuration;rearCircuitPaths.Clear();
                rearSections=panel.Tiles.Where(t=>t.Section!=null).ToLookup(t=>t.Section.Segment);
                rearCircuits=desks.Blocks.Values.Where(b=>b.IsCircuit)
                    .SelectMany(b=>b.Path.Select(p=>p.Section.Segment).Distinct(),(block,segment)=>(block,segment))
                    .ToLookup(item=>item.segment,item=>item.block);
            }
            foreach(var run in runs) {
                var tile=RearTile(run.Rear);
                if(tile==null)continue;
                var at=(tile.X,tile.Y);
                rearDots.TryGetValue(at,out var existing);
                rearDots[at]=existing|(run.Route.Shunting?2:1);
            }
        }

        PanelTile RearTile(TrainRear rear) {
            var exact=rearSections[rear.Segment].Where(t=>
                rear.Meters>=t.Section.From&&rear.Meters<t.Section.To).Take(2).ToArray();
            if(exact.Length==1)return exact[0];
            if(exact.Length>1)return null;
            PanelTile found=null;
            foreach(var block in rearCircuits[rear.Segment]) {
                double? distance=TrainRearDiagram.Fraction(block.Path,rear);
                if(!distance.HasValue)continue;
                if(!rearCircuitPaths.TryGetValue(block.Id,out var cells)) {
                    try {
                        var paths=CircuitDiagramAssignment.Paths(panel,block.BoundaryA,block.BoundaryB,DiagramBoundary,CanonicalBoundaryId)
                            .Where(path=>path.Length>=2&&path.All(tile=>TileBlocks(tile).Contains(block.Id)||
                                tile.CircuitRails?.Values.Contains(block.Id)==true)).Take(2).ToArray();
                        cells=paths.Length==1?paths[0]:Array.Empty<PanelTile>();
                    }catch(InvalidOperationException){cells=Array.Empty<PanelTile>();}
                    rearCircuitPaths[block.Id]=cells;
                }
                if(cells.Length==0)continue;
                if(found!=null)return null;
                found=cells[TrainRearDiagram.FieldIndex(cells.Length,distance.Value)];
            }
            return found;
        }
    }
}
