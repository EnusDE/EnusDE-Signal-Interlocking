using System;
using System.Collections.Generic;
using System.Linq;

namespace EnusDE.Signaltechnik {
    public sealed class TrainRear {
        public string Segment;
        public double Meters;
        public bool Reverse;
        [Newtonsoft.Json.JsonIgnore] public bool Valid=>!string.IsNullOrWhiteSpace(Segment)&&Segment.Length<=128&&Meters>=0&&!double.IsInfinity(Meters);
        public TrainRear Copy()=>new TrainRear{Segment=Segment,Meters=Meters,Reverse=Reverse};
    }

    public static class TrainProgressJoin {
        const double Tolerance=.01;
        public static double Length(IEnumerable<DirectedRouteSection> path)=>path.Sum(p=>p.Section.To-p.Section.From);
        internal static bool Overlap(RouteDefinition previous,RouteDefinition next)=>
            previous.Path.Any(a=>next.Path.Any(b=>a.Section.Overlaps(b.Section)));
        public static double? Offset(RouteDefinition previous,bool exitProved,RouteDefinition next) {
            if(previous?.Path?.Count is not >0||next?.Path?.Count is not >0||Overlap(previous,next))return null;
            double length=Length(previous.Path);
            var oldEnd=previous.Path[previous.Path.Count-1];
            var newStart=next.Path[0];
            double oldMeters=oldEnd.Reverse?oldEnd.Section.From:oldEnd.Section.To;
            double newMeters=newStart.Reverse?newStart.Section.To:newStart.Section.From;
            if(previous.Exit==next.Entry&&previous.ExitAnchor==next.EntryAnchor&&!string.IsNullOrEmpty(previous.ExitAnchor))
                return length;
            if(oldEnd.Section.Segment==newStart.Section.Segment&&oldEnd.Reverse==newStart.Reverse&&Math.Abs(oldMeters-newMeters)<=Tolerance)
                return length;
            var forward=exitProved?Distance(previous.ExitContinuation,newStart.Section.Segment,newMeters,newStart.Reverse):null;
            var backward=Distance(next.EntryApproach,oldEnd.Section.Segment,oldMeters,!oldEnd.Reverse);
            if(forward.HasValue&&backward.HasValue&&Math.Abs(forward.Value-backward.Value)>Tolerance)return null;
            var gap=forward??backward;
            return gap.HasValue?length+gap.Value:null;
        }

        static double? Distance(IEnumerable<DirectedRouteSection> path,string segment,double meters,bool reverse) {
            if(path==null)return null;
            double distance=0;
            double? result=null;
            foreach(var piece in path) {
                var span=piece.Section;
                if(span.Segment==segment&&meters>=span.From-Tolerance&&meters<=span.To+Tolerance) {
                    if(piece.Reverse!=reverse)return null;
                    double at=distance+(reverse?span.To-meters:meters-span.From);
                    if(result.HasValue&&Math.Abs(result.Value-at)>Tolerance)return null;
                    result=at;
                }
                distance+=span.To-span.From;
            }
            return result;
        }

        internal static bool LocateConnector(IReadOnlyList<DirectedRouteSection> path,string segment,double meters,out double progress,out bool reverse) {
            progress=0;reverse=false;
            if(path==null)return false;
            var detail=path.FirstOrDefault(p=>p.Section.Segment==segment&&meters>=p.Section.From-Tolerance&&meters<=p.Section.To+Tolerance);
            if(detail==null)return false;
            var at=Distance(path,segment,meters,detail.Reverse);
            if(!at.HasValue)return false;
            progress=at.Value;reverse=detail.Reverse;
            return true;
        }

        public static bool Locate(RouteDefinition route,bool exitProved,string segment,double meters,out double progress,out bool reverse) {
            reverse=false;
            if(!RouteSignals.Position(route,segment,meters,out progress,exitProved))return false;
            double distance=progress;
            if(distance<0) {
                var approach=route.EntryApproach.FirstOrDefault(p=>p.Section.Segment==segment&&meters>=p.Section.From-.001&&meters<=p.Section.To+.001);
                if(approach==null)return false;
                reverse=!approach.Reverse;
                return true;
            }
            var piece=route.Path.Concat(exitProved?route.ExitContinuation??Enumerable.Empty<DirectedRouteSection>():Enumerable.Empty<DirectedRouteSection>())
                .FirstOrDefault(p=>p.Section.Segment==segment&&meters>=p.Section.From-.001&&meters<=p.Section.To+.001);
            if(piece==null)return false;
            reverse=piece.Reverse;
            return true;
        }
    }

    public static class TrainRearDiagram {
        public static double? Fraction(IReadOnlyList<DirectedRouteSection> path,TrainRear rear) {
            double total=0;
            double? position=null;
            foreach(var part in path) {
                var span=part.Section;
                if(span.Segment==rear.Segment&&rear.Meters>=span.From-.001&&rear.Meters<=span.To+.001) {
                    double at=total+(part.Reverse?span.To-rear.Meters:rear.Meters-span.From);
                    if(position.HasValue&&Math.Abs(position.Value-at)>.01)return null;
                    position=at;
                }
                total+=span.To-span.From;
            }
            return total>0&&position.HasValue?Math.Min(1,Math.Max(0,position.Value/total)):null;
        }
        public static int FieldIndex(int count,double fraction)=>(int)Math.Floor(Math.Min(1,Math.Max(0,fraction))*(count-1)+.5);
    }
}
