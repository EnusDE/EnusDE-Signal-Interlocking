using System;
using System.Collections.Generic;
using System.Linq;

namespace EnusDE.Signaltechnik {
    public sealed partial class SignalRuntime {
        sealed class WaypointPreparation {
            public string Key,Intent,Source,Destination,Target;
            public RouteKind Kind;
            public long Configuration,Installation;
            public bool Ready;
            public Exception Error;
            public readonly List<RouteChainPlan> Plans=new List<RouteChainPlan>();
        }

        readonly Dictionary<string,WaypointPreparation> waypointPreparations=new Dictionary<string,WaypointPreparation>();

        IEnumerable<MarkerRecord> WaypointAuxiliaries(DeskDefinition station)=>station.Panel.Tiles.Where(t=>!t.ReadOnlySignal&&t.Target?.Function==AuxiliaryFunction.RouteDestination)
            .Select(t=>t.Target.Id).Distinct().Where(id=>BoundLineTarget(id)==null).Select(AuxiliaryEndpoint).Where(s=>s!=null);
        MovementRole AutomaticWaypointMovement(MarkerRecord source,WaypointApproach approach) {
            var station=SignalStation(source.Id);if(station==null)return MovementRole.Train;
            var auxiliary=WaypointAuxiliaries(station).ToArray();
            // Include unavailable physical signals in the static train query: their failure must not trigger shunting.
            return WaypointMovementPolicy.Choose(MovementRole.Unassigned,
                SignalCatalogue.Supports(source,false,false)||SignalCatalogue.Supports(source,false,true),SignalCatalogue.Supports(source,true,false),
                ()=>WaypointRoutePolicy.Destination(approach,source,SignalObjects,auxiliary,false)!=null,
                ()=>{var target=WaypointRoutePolicy.Destination(approach,source,SignalObjects,auxiliary,true);return target!=null&&WaypointMovementPolicy.ProvenLocalAlternative(approach,source,target,
                    auxiliary.Any(a=>a.Id==target.Id)||SignalStation(target.Id)?.Id==station.Id,desks.FreeLines);});
        }
        MarkerRecord WaypointDestination(string signal,MovementRole role,WaypointApproach approach,out MarkerRecord source,out RouteKind kind) {
            source=Object(signal);
            bool shunting=role==MovementRole.Shunt;
            kind=RouteMovement.Default(source,shunting);
            if(source==null||role==MovementRole.Unassigned||OperatingState(signal)!=SignalOperatingState.Active||!SignalCatalogue.Supports(source,shunting,kind==RouteKind.Slow))
                throw new InvalidOperationException(LocalText.Select("The next signal cannot authorize this movement.","Das nächste Signal kann diese Fahrart nicht freigeben."));
            var station=SignalStation(signal);
            if(station==null)throw new InvalidOperationException(LocalText.Select("Assign the start signal to a local interlocking first.","Zuerst das Startsignal einem örtlichen Stellwerk zuordnen."));
            // An unbound local stop must not turn a line departure into a same-desk route.
            var auxiliary=!shunting&&(WaypointLeavesStation(source,false)||WaypointLinePolicy.IsLineDeparture(desks.FreeLines,source.Id))?
                WaypointLinePolicy.ArrivalTargets(desks.FreeLines,source.Id).Distinct().Where(id=>BoundLineTarget(id)==null).Select(AuxiliaryEndpoint).Where(s=>s!=null):
                WaypointAuxiliaries(station);
            auxiliary=auxiliary.Where(a=>!auxiliaryTargets.TryGetValue(a.Id,out var setting)||setting.WaypointSignal==null||
                setting.WaypointSignal==signal&&WaypointRoutePolicy.AtConfiguredStop(approach,a));
            var target=WaypointRoutePolicy.Destination(approach,source,SignalObjects,auxiliary,shunting,s=>!IgnoreOwnSignal(s.Id));
            if(target==null)throw new InvalidOperationException(approach.EndsAtTurnback?
                LocalText.Select("The planned reversal comes before a reachable route destination. Set the waypoint so the entire train can reach the destination and clear the points.","Der geplante Richtungswechsel liegt vor einem erreichbaren Fahrstraßenziel. Wegpunkt so setzen, dass der gesamte Zug das Ziel erreicht und die Weichen freifährt."):
                LocalText.Select("No reachable signal or auxiliary destination for this waypoint leg.","Kein erreichbares Signal oder Hilfsziel für diesen Wegpunktabschnitt."));
            WaypointLinePolicy.RequiredPath(desks.FreeLines,station.Id,SignalStation(target.Id)?.Id,source,target,shunting,WaypointLeavesStation(source,shunting));
            if(!AuxiliaryTarget.IsEndpoint(target)&&OperatingState(target.Id)!=SignalOperatingState.Active)
                throw new InvalidOperationException(LocalText.Select("The next destination signal is unavailable.","Das nächste Zielsignal ist nicht verfügbar."));
            return target;
        }
        bool IsConfiguredWaypointStop(string id,string signal)=>auxiliaryTargets.TryGetValue(id,out var target)&&target.WaypointSignal==signal;

        internal void ApplyConfiguredWaypointStop(Model.Car car,string id) {
            RequireWaypointReady(car);
            var endpoint=AuxiliaryEndpoint(id);
            if(endpoint==null||!auxiliaryTargets.TryGetValue(id,out var target)||target.WaypointSignal==null||BoundLineTarget(id)!=null||
                !ButtonSignal(target.WaypointSignal))
                throw new InvalidOperationException(WindowText("The selected turnback stop or signal is unavailable.","Der gewählte Wendepunkt oder sein Signal ist nicht verfügbar."));
            var cars=AutomationNative.Consist(car);
            var ids=cars.Select(c=>c.id).ToArray();
            if(!world.TrainStopped(ids)||!WaypointAutomationEnabled(car)||!AutomationNative.HasUniqueWaypointDriver(car,cars)||
                engine.Active.Any(r=>(r.Entered||r.Permitted)&&(r.TrainCars??r.ExpectedWaypointCars)?.Contains(car.id)==true))
                throw new InvalidOperationException(WindowText("Stop the train clear of its previous route and enable waypoint automation first.","Zuerst den Zug außerhalb der vorherigen Fahrstraße zum Stillstand bringen und die Wegpunkt-Automatik einschalten."));
            var intent=AutomationNative.Intent(car);
            if(!AutomationNative.TryWaypointApproach(car,intent,out var approach,out var reason))
                throw new InvalidOperationException(reason??WindowText("Set an active waypoint past the turnback stop first.","Zuerst einen aktiven Wegpunkt hinter dem Wendepunkt setzen."));
            var next=approach.NextSignal(SignalObjects.Where(s=>!s.Planned&&(s.Kind==MarkerRecord.Main||s.Kind==MarkerRecord.Shunt)&&!IgnoreOwnSignal(s.Id)),WaypointFirstSignalRange);
            var role=WaypointMovementSelection(car);
            if(next?.Id!=target.WaypointSignal||!approach.TryLocateAhead(next,out double start,WaypointFirstSignalRange)||
                !approach.TryLocate(endpoint.Anchor.Segment,endpoint.Anchor.Meters,out double stop,out bool reverse)||
                reverse!=endpoint.FacingReverse||stop<=start+.02||role==MovementRole.Train&&!target.Train||role==MovementRole.Shunt&&!target.Shunt)
                throw new InvalidOperationException(WindowText("The current directed waypoint path must reach the stop after its next governing signal in the selected movement type.","Der aktuelle Wegpunktfahrweg muss nach seinem nächsten zuständigen Signal bis zum Wendepunkt in der gewählten Fahrart führen."));
            if(engine.ForSignal(next.Id)?.Permitted==true)
                throw new InvalidOperationException(WindowText("Wait for the route at the governing signal to be released before changing the waypoint.","Vor dem Ändern des Wegpunkts die Auflösung der Fahrstraße am zuständigen Signal abwarten."));
            if(!AutomationNative.SetVerifiedWaypoint(car,intent,SignalWorldBridge.Location(endpoint)))
                throw new InvalidOperationException(WindowText("The Auto Engineer did not accept the selected stop. Check its current waypoint.","Der Auto Engineer hat den Wendepunkt nicht übernommen. Aktuellen Wegpunkt prüfen."));
            if(role==MovementRole.Unassigned&&target.Shunt&&!target.Train)SetWaypointMovement(car,MovementRole.Shunt);
            var duty=GetWaypointDuty(car);
            SetWaypointStatus(car.id,duty,"turnback_selected",target.Caption+" · "+WindowText("Turnback stop sent to the Auto Engineer.","Wendepunkt an den Auto Engineer übergeben."),next);
        }
        bool WaypointLeavesStation(MarkerRecord source,bool shunting) {
            var role=SignalRolePolicy.Current(desks,source.Id);
            return role==SignalDuty.Block||!shunting&&role==SignalDuty.Exit;
        }

        bool TryPreparedWaypointRoutes(AutomaticRequest request,AutomationIntent intent,MovementRole role,WaypointApproach approach,out List<RouteChainPlan> plans) {
            plans=null;
            MarkerRecord source,target;
            RouteKind kind;
            try{target=WaypointDestination(request.Signal,role,approach,out source,out kind);}
            catch{CancelWaypointPreparation(request.Id);throw;}
            string sourceAnchor=SignalWorldBridge.AnchorKey(source),destinationAnchor=SignalWorldBridge.AnchorKey(target);
            var shared=Entry.Shared;
            if(waypointPreparations.TryGetValue(request.Id,out var previous)) {
                if(previous.Intent==intent.Signature&&previous.Kind==kind&&previous.Target==target.Id&&previous.Source==sourceAnchor&&previous.Destination==destinationAnchor&&
                    previous.Configuration==shared.ConfigurationVersion&&previous.Installation==shared.InstallationVersion&&(previous.Ready||routeWork.Contains(previous.Key))) {
                    if(!previous.Ready)return false;
                    if(previous.Error!=null) {
                        waypointPreparations.Remove(request.Id);
                        throw previous.Error;
                    }
                    plans=previous.Plans.Where(plan=>WaypointRoutePolicy.Matches(approach,source,target,kind,plan)).ToList();
                    if(plans.Count==0)throw new InvalidOperationException(LocalText.Select("No route matches the directed waypoint path.","Keine Fahrstraße passt zum gerichteten Wegpunktfahrweg."));
                    return true;
                }
                CancelWaypointPreparation(request.Id);
            }
            request.Target=target.Id;
            var prepared=new WaypointPreparation {
                Key="waypoint/"+request.Id,Intent=intent.Signature,Kind=kind,Target=target.Id,Source=sourceAnchor,Destination=destinationAnchor,
                Configuration=shared.ConfigurationVersion,Installation=shared.InstallationVersion
            };
            string selectedWorld=scope;
            IEnumerable<bool> Prepare() {
                foreach(bool step in PrepareRoutePlans(request.Signal,target.Id,kind,prepared.Plans,phase=>{
                    request.Reason=phase;
                    routeWorkProgress=Code(request.Signal)+" → "+Code(target.Id)+" · "+phase;
                },true))yield return step;
                prepared.Ready=true;
            }
            bool IsCurrent()=>RouteWorkAvailable&&scope==selectedWorld&&request.Stage==AutomaticRequestStage.Waiting&&
                Entry.Shared.ConfigurationVersion==prepared.Configuration&&Entry.Shared.InstallationVersion==prepared.Installation;
            if(!routeWork.Enqueue(prepared.Key,()=>Prepare().GetEnumerator(),IsCurrent,error=>{prepared.Error=error;prepared.Ready=true;}))
                throw new InvalidOperationException(LocalText.Select("Waypoint route is already being prepared.","Die Wegpunktfahrstraße wird bereits vorbereitet."));
            waypointPreparations.Add(request.Id,prepared);
            request.Reason=LocalText.Select("Preparing waypoint route.","Wegpunktfahrstraße wird vorbereitet.");
            return false;
        }

        void RequireWaypointPlan(AutomaticRequest request,MovementRole role,WaypointApproach approach,RouteChainPlan plan) {
            var target=WaypointDestination(request.Signal,role,approach,out var source,out var kind);
            if(!WaypointRoutePolicy.Matches(approach,source,target,kind,plan))
                throw new InvalidOperationException(LocalText.Select("The route no longer matches the current waypoint path.","Die Fahrstraße passt nicht mehr zum aktuellen Wegpunktfahrweg."));
            var route=plan.Routes[0];
            bool external=NeedsDirectionCoordination(route);
            if(role==MovementRole.Shunt&&external)
                throw new InvalidOperationException(LocalText.Select("A waypoint shunt must stay within its local interlocking and station boundaries.","Eine Wegpunkt-Rangierfahrt muss innerhalb ihres örtlichen Stellwerks und der Bahnhofsgrenzen bleiben."));
            var requiredLine=WaypointLinePolicy.RequiredPath(desks.FreeLines,SignalStation(source.Id)?.Id,SignalStation(target.Id)?.Id,source,target,route.Shunting,
                WaypointLeavesStation(source,route.Shunting),route.Path,external);
            if(requiredLine!=null&&!WaypointLinePolicy.Covers(requiredLine,route.Path))
                throw new InvalidOperationException(LocalText.Select("The waypoint does not follow the configured line through to the target signal.","Der Wegpunkt folgt der eingerichteten Strecke nicht durchgehend bis zum Zielsignal."));
        }

        void CancelWaypointPreparation(string id) {
            if(!waypointPreparations.TryGetValue(id,out var preparation))return;
            routeWork.Cancel(preparation.Key);
            waypointPreparations.Remove(id);
        }

        void ClearWaypointPreparations() {
            foreach(string id in waypointPreparations.Keys.ToArray())CancelWaypointPreparation(id);
        }
    }
}
