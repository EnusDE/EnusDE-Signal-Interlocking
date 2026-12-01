using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Model;
using Model.AI;
using Track;
using UI.Builder;

namespace EnusDE.Signaltechnik {
    public static class WaypointSwitchPolicy {
        public static bool Protect(bool electric,bool blockCoordination,bool optionalProtection,Func<bool> mapped)=>
            electric||blockCoordination&&optionalProtection&&mapped();
    }
    // Restrict only native waypoint-planner commands. Player input and the route engine keep their normal paths.
    public sealed class AutomationHooks:IDisposable {
        const string PatchId="enusde.signaltechnik.automation";
        static Func<string,bool> protectedPoint;
        static Action<UIPanelBuilder,Car,Func<bool>> carPanel;
        static Func<Car,bool> waypointTurnAllowed;
        Harmony harmony;
        const BindingFlags PlannerInstance=BindingFlags.Instance|BindingFlags.NonPublic;
        static readonly MethodInfo setDirection=typeof(AutoEngineerPlanner).GetMethod("SetDirection",PlannerInstance,null,new[]{typeof(bool)},null);
        static readonly Action<AutoEngineerPlanner,bool> setNativeDirection=setDirection==null?null:
            (Action<AutoEngineerPlanner,bool>)Delegate.CreateDelegate(typeof(Action<AutoEngineerPlanner,bool>),setDirection);
        static readonly FieldInfo stopDistance=typeof(AutoEngineerPlanner).GetField("_manualStopDistance",PlannerInstance);
        static readonly ConstructorInfo nullableFloat=typeof(float?).GetConstructor(new[]{typeof(float)});
        static readonly MethodInfo ctc=typeof(TrackNode).GetProperty("IsCTCSwitch").GetGetMethod();
        static readonly MethodInfo unlocked=typeof(TrackNode).GetProperty("IsCTCSwitchUnlocked").GetGetMethod();
        public static MethodInfo SwitchSearchTarget()=>typeof(AutoEngineerPlanner).GetMethod("CheckThrowable",BindingFlags.Static|BindingFlags.NonPublic);
        public static MethodInfo VehicleTabTarget()=>VehicleTabTarget(typeof(UI.CarInspector.CarInspector));
        public static MethodInfo VehicleTabTarget(Type inspector) {
            var matches=inspector.GetMethods(BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public|BindingFlags.DeclaredOnly)
                .Where(m=>(m.Name.StartsWith("<BuildContent>",StringComparison.Ordinal)||m.Name.StartsWith("<PopulatePanel>",StringComparison.Ordinal))
                    &&m.ReturnType==typeof(void)&&m.GetParameters().Length==1&&m.GetParameters()[0].ParameterType==typeof(UITabbedPanelBuilder)).ToArray();
            if(matches.Length!=1)throw new MissingMethodException(inspector.FullName,"Unique vehicle tab builder (BuildContent/PopulatePanel, UITabbedPanelBuilder)");
            return matches[0];
        }
        public void Start(Func<string,bool> protect,Action<UIPanelBuilder,Car,Func<bool>> panel,Func<Car,bool> allowWaypointTurn) {
            Dispose();protectedPoint=protect;carPanel=panel;waypointTurnAllowed=allowWaypointTurn;
            try {
                harmony=new Harmony(PatchId);var flags=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
                harmony.Patch(typeof(AutoEngineerPlanner).GetMethod("TrySetSwitch",flags,null,new[]{typeof(TrackNode),typeof(bool)},null)??throw new MissingMethodException("AutoEngineerPlanner.TrySetSwitch"),
                    transpiler:new HarmonyMethod(typeof(AutomationHooks),nameof(GateCtc)));
                harmony.Patch(typeof(AutoEngineerPlanner).GetMethod("SetSwitchThrown",flags,null,new[]{typeof(TrackNode),typeof(bool)},null)??throw new MissingMethodException("AutoEngineerPlanner.SetSwitchThrown"),
                    prefix:new HarmonyMethod(typeof(AutomationHooks),nameof(BeforeSetSwitch)));
                harmony.Patch(SwitchSearchTarget()??throw new MissingMethodException("AutoEngineerPlanner.CheckThrowable"),
                    transpiler:new HarmonyMethod(typeof(AutomationHooks),nameof(GateCtc)));
                if(setDirection==null||stopDistance?.FieldType!=typeof(float?))throw new MissingMethodException("AutoEngineerPlanner waypoint direction/stop fields");
                harmony.Patch(typeof(AutoEngineerPlanner).GetMethod("TickRoute",PlannerInstance)??throw new MissingMethodException("AutoEngineerPlanner.TickRoute"),
                    transpiler:new HarmonyMethod(typeof(AutomationHooks),nameof(GateWaypointDirection)));
                harmony.Patch(typeof(AutoEngineerPlanner).GetMethod("SetInitialDirection",PlannerInstance)??throw new MissingMethodException("AutoEngineerPlanner.SetInitialDirection"),
                    transpiler:new HarmonyMethod(typeof(AutomationHooks),nameof(GateInitialDirection)));
                harmony.Patch(VehicleTabTarget(),postfix:new HarmonyMethod(typeof(AutomationHooks),nameof(AfterVehicleTabs)));
            }catch{Dispose();throw;}
        }
        static bool Protected(TrackNode node){try{return node!=null&&protectedPoint?.Invoke(node.id)==true;}catch{return true;}}
        static bool IsCtc(TrackNode node)=>Protected(node)||node.IsCTCSwitch;
        static bool IsUnlocked(TrackNode node)=>!Protected(node)&&node.IsCTCSwitchUnlocked;
        static bool BeforeSetSwitch(TrackNode __0)=>!Protected(__0);
        static bool TrySetWaypointDirection(AutoEngineerPlanner planner,bool forward) {
            var car=AutomationNative.ReversingWaypointCar(planner,forward);
            if(car!=null&&waypointTurnAllowed?.Invoke(car)==false)return false;
            setNativeDirection(planner,forward);
            return true;
        }
        static void SetInitialWaypointDirection(AutoEngineerPlanner planner,bool forward) {
            if(!TrySetWaypointDirection(planner,forward))stopDistance.SetValue(planner,(float?)0f);
        }
        static IEnumerable<CodeInstruction> GateInitialDirection(IEnumerable<CodeInstruction> instructions) {
            var list=instructions.ToList();
            var calls=list.Where(code=>code.Calls(setDirection)).ToArray();
            if(calls.Length!=2)throw new InvalidOperationException("Unexpected Auto Engineer initial-direction calls.");
            foreach(var call in calls) {call.opcode=OpCodes.Call;call.operand=AccessTools.Method(typeof(AutomationHooks),nameof(SetInitialWaypointDirection));}
            return list;
        }
        static IEnumerable<CodeInstruction> GateWaypointDirection(IEnumerable<CodeInstruction> instructions,ILGenerator generator) {
            var list=instructions.ToList();
            var indices=Enumerable.Range(0,list.Count).Where(i=>list[i].Calls(setDirection)).ToArray();
            if(indices.Length!=1||indices[0]+5>=list.Count||
                list[indices[0]+5].opcode!=OpCodes.Stfld||!Equals(list[indices[0]+5].operand,stopDistance))
                throw new InvalidOperationException("Unexpected Auto Engineer reversal and stop-distance sequence.");
            int index=indices[0];
            var allowed=generator.DefineLabel();
            list[index].opcode=OpCodes.Call;list[index].operand=AccessTools.Method(typeof(AutomationHooks),nameof(TrySetWaypointDirection));
            list[index+1].labels.Add(allowed);
            list.InsertRange(index+1,new[]{
                new CodeInstruction(OpCodes.Brtrue,allowed),new CodeInstruction(OpCodes.Ldarg_0),new CodeInstruction(OpCodes.Ldc_R4,0f),
                new CodeInstruction(OpCodes.Newobj,nullableFloat),new CodeInstruction(OpCodes.Stfld,stopDistance),new CodeInstruction(OpCodes.Ret)
            });
            return list;
        }
        static IEnumerable<CodeInstruction> GateCtc(IEnumerable<CodeInstruction> instructions) {
            var list=instructions.ToList();int first=0,second=0;
            foreach(var code in list) {
                if(code.Calls(ctc)){code.opcode=OpCodes.Call;code.operand=AccessTools.Method(typeof(AutomationHooks),nameof(IsCtc));first++;}
                else if(code.Calls(unlocked)){code.opcode=OpCodes.Call;code.operand=AccessTools.Method(typeof(AutomationHooks),nameof(IsUnlocked));second++;}
            }
            if(first!=1||second!=1)throw new InvalidOperationException("Native Weichen-KI hat eine unbekannte CTC-Prüfung. Automatik bleibt nicht verfügbar.");return list;
        }
        static void AfterVehicleTabs(object __instance,UITabbedPanelBuilder __0) {
            try {
                var field=AccessTools.Field(__instance.GetType(),"_car");var car=field?.GetValue(__instance) as Car;
                if(car==null||!car.IsLocomotive)return;
                __0.AddTab(LocalText.Select("Signalling","Signaltechnik"),"enusde.signaltechnik.vehicle",builder=>{
                    var selected=field.GetValue(__instance) as Car;
                    var draw=carPanel;
                    if(selected!=null&&draw!=null)
                        draw(builder,selected,()=>selected!=null&&ReferenceEquals(carPanel,draw)&&ReferenceEquals(field.GetValue(__instance),selected));
                });
            }catch{/* An optional info tab must not break the native inspector. */}
        }
        public void Dispose(){if(harmony!=null){harmony.UnpatchAll(PatchId);harmony=null;}protectedPoint=null;carPanel=null;waypointTurnAllowed=null;}
    }
}
