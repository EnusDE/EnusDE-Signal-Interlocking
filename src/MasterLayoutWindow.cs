using System;
using System.Linq;
using System.Collections.Generic;
using UI;
using UI.Builder;
using UI.Windows;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace EnusDE.Signaltechnik {
    public sealed partial class SignalRuntime {
        RectTransform masterLayoutRoot;
        PanelView masterLayoutView;ScrollRect masterLayoutScroll;
        PopupMenu masterLayoutPopup;
        string masterLayoutDesk,masterLayoutModule,masterLayoutMessage;
        bool masterLayoutFit=true,masterLayoutMoving;
        float masterLayoutZoom=1;
        Vector2 masterLayoutPosition;
        int masterLayoutColumns,masterLayoutRows;
        void PrepareMasterLayout(string id) {
            if(masterLayoutDesk!=id)masterLayoutModule=null;
            masterLayoutDesk=id;
            masterLayoutFit=true;
            masterLayoutMoving=false;
            masterLayoutColumns=masterLayoutRows=0;
            masterLayoutMessage=null;
        }
        void OpenMasterLayout() {
            RequireEdit();if(!editingWorkspace)throw new InvalidOperationException(WindowText("Open the editor first.","Zuerst den Editor öffnen."));
            var master=CurrentDesk?.IsMaster==true?CurrentDesk:desks.Desks.Single(d=>d.Global);
            if(deskId!=master.Id)SelectDesk(master.Id,false);
            PrepareMasterLayout(master.Id);
            Mode(16);
        }
        void ReleaseMasterLayoutSurface() {
            masterLayoutPopup?.Dismiss();masterLayoutPopup=null;
            if(masterLayoutRoot!=null){masterLayoutRoot.gameObject.SetActive(false);Destroy(masterLayoutRoot.gameObject);}
            masterLayoutRoot=null;masterLayoutView=null;masterLayoutScroll=null;
        }
        void BuildMasterLayout(UIPanelBuilder builder) {
            ReleaseWorkspaceCanvas();
            var master=desks?.Desks.FirstOrDefault(d=>d.IsMaster&&d.Id==masterLayoutDesk);
            if(master==null||!editingWorkspace){builder.AddLabel(WindowText("Reopen the module view from the editor.","Modultafel erneut aus dem Editor öffnen."));return;}
            string target=master.Id,worldScope=scope;long version=Entry.Shared.ConfigurationVersion;
            var window=builder.VStack(_=>{}).GetComponentInParent<Window>();
            var root=masterLayoutRoot=WorkspaceSurface.Rect(window.transform,"Master module layout");CoverGameViewport(window,root);root.SetAsLastSibling();
            bool Alive()=>editingWorkspace&&panelPage==16&&PanelVisible&&scope==worldScope&&root==masterLayoutRoot&&root.gameObject.activeInHierarchy&&target==deskId&&target==masterLayoutDesk;
            void Check(){RequireEdit();if(!Alive()||Entry.Shared.ConfigurationVersion!=version)throw new InvalidOperationException(WindowText("The module layout changed. Refresh this view before editing.","Modulanordnung wurde geändert. Vor dem Bearbeiten die Ansicht aktualisieren."));}
            void Refresh(){
                if(masterLayoutView!=null)masterLayoutZoom=masterLayoutView.Zoom;
                if(masterLayoutScroll?.content!=null)masterLayoutPosition=masterLayoutScroll.content.anchoredPosition;
                CustomWindowHandle.Create(WindowId)?.SetNeedsRebuild();
            }
            void Edit(string id)=>Act(()=>{Check();OpenEditorCatalogue();EnterEditorDesk(id);});
            void Unlink(string id)=>Act(()=>{Check();SaveAutomation(d=>d.Modules.RemoveAll(m=>m.Desk==id&&MasterDiagram.Owner(d,m)==target));masterLayoutMessage=WindowText("Module unlinked; its local diagram is retained.","Modul gelöst; das örtliche Gleisbild bleibt erhalten.");Refresh();});
            var surface=root.gameObject.AddComponent<MasterLayoutSurface>();
            surface.Initialize(root,WindowText("ESTW · Edit overview","ESTW · Übersicht bearbeiten"),master.Code+" · "+master.Name);
            BuildWorkspaceCommands(surface.Header,true,upperRow:true);
            surface.Notice=()=>workspaceActionError??masterLayoutMessage??(masterLayoutMoving?
                WindowText("Drag a module to move it.","Ein Modul zum Verschieben ziehen."):
                WindowText("Drag to pan. Click a module to select it.","Ziehen verschiebt den Ausschnitt. Klick wählt ein Modul aus."));
            var document=MasterDiagram.Project(desks,target,true);
            (masterLayoutColumns,masterLayoutRows)=MasterLayoutGeometry.RetainExtent(document.Columns,document.Rows,masterLayoutColumns,masterLayoutRows);
            document.Columns=masterLayoutColumns;document.Rows=masterLayoutRows;
            surface.Document=document;
            var viewport=WorkspaceSurface.Rect(surface.Frame,"Module viewport");WorkspaceSurface.Fill(viewport,0,0,12,12);viewport.gameObject.AddComponent<RectMask2D>();
            var scroll=masterLayoutScroll=surface.Frame.gameObject.AddComponent<ScrollRect>();scroll.viewport=viewport;scroll.horizontal=scroll.vertical=true;scroll.inertia=false;scroll.movementType=ScrollRect.MovementType.Clamped;
            var drawing=WorkspaceSurface.Rect(viewport,"Linked module diagram");var view=masterLayoutView=drawing.gameObject.AddComponent<PanelView>();
            DeskModule Hit(int x,int y)=>MasterDiagram.At(desks,target,x,y);
            PanelRegion Selection(){var module=desks.Modules.FirstOrDefault(m=>m.Desk==masterLayoutModule&&MasterDiagram.Owner(desks,m)==target);if(module==null)return null;var doc=desks.Desks.Single(d=>d.Id==module.Desk).Panel;return new PanelRegion{X=module.X,Y=module.Y,Width=doc.Columns,Height=doc.Rows};}
            UIPanel section=null;
            void SelectModule(string id,bool focus) {
                if(!Alive())return;
                masterLayoutModule=id;masterLayoutMessage=null;
                var area=Selection();
                if(focus&&area!=null&&!masterLayoutMoving)surface.Fit(area);
                else view.Refresh();
                section?.SetNeedsRebuild();
                surface.ThemeSoon();
            }
            void BuildControls(UIPanelBuilder c) {
                c.AddButton(WindowText("Switch interlocking","Stellwerk wechseln"),()=>Act(()=>{Check();OpenEditorCatalogue();}));
                c.AddButton(WindowText("Open line / GWB","Freie Strecke / GWB"),()=>Act(()=>{Check();OpenFreeLines();}));
                c.AddButton(WindowText("Edit master line fields","ESTW-Streckenfelder bearbeiten"),()=>Edit(target));
                var linked=desks.Modules.Where(m=>MasterDiagram.Owner(desks,m)==target).Select(m=>m.Desk).ToHashSet();
                var locals=desks.Desks.Where(d=>!d.IsMaster).OrderBy(d=>d.Code,StringComparer.OrdinalIgnoreCase).ToArray();
                if(locals.Length==0) {
                    c.AddLabel(WindowText("No local interlockings in this save.","In diesem Spielstand gibt es noch keine Ortsstellwerke."));
                    c.AddButton(WindowText("Create local interlocking","Ortsstellwerk anlegen"),()=>Act(()=>{Check();OpenEditorCatalogue();OpenCatalogueForm("");}));
                    return;
                }
                var selected=locals.FirstOrDefault(d=>d.Id==masterLayoutModule);
                if(selected!=null) {
                    string id=selected.Id;
                    c.AddSection(selected.Code+" · "+selected.Name);
                    c.AddButton(WindowText("Edit local track diagram","Örtliches Gleisbild bearbeiten"),()=>Edit(id));
                    if(linked.Contains(id))c.AddButton(WindowText("Unlink from this ESTW","Aus diesem ESTW lösen"),()=>Unlink(id));
                    else c.AddButton(WindowText("Link into this ESTW","In dieses ESTW einbinden"),()=>Act(()=>{
                        Check();SaveAutomation(d=>d.Modules.Add(MasterDiagram.Suggest(d,id,target)));masterLayoutFit=!masterLayoutMoving;Refresh();
                    }));
                }
                c.AddSection(WindowText("Linked local interlockings","Eingebundene Ortsstellwerke")+" ("+linked.Count+")");
                if(linked.Count==0)c.AddLabel(WindowText("Choose a local interlocking below to link it here.","Wähle unten ein Ortsstellwerk aus, um es hier einzubinden."));
                foreach(var local in locals.Where(d=>linked.Contains(d.Id)))c.AddButton(local.Code+" · "+local.Name,()=>SelectModule(local.Id,true));
                var available=locals.Where(d=>!linked.Contains(d.Id)).ToArray();
                c.AddSection(WindowText("Available local interlockings","Verfügbare Ortsstellwerke")+" ("+available.Length+")");
                foreach(var local in available)c.AddButton(local.Code+" · "+local.Name,()=>SelectModule(local.Id,false));
            }
            var controls=builder.VScrollView(c=>section=c.AddRebuildableSection(BuildControls));
            controls.SetParent(surface.Sidebar,false);WorkspaceSurface.Fill(controls,8,48,8,8);
            (controls.GetComponent<LayoutElement>()??controls.gameObject.AddComponent<LayoutElement>()).ignoreLayout=true;
            surface.ThemeSoon();
            PanelVisual Read(int x,int y){var tile=document.At(x,y);var signal=tile==null?null:Object(tile.Reference);return new PanelVisual{Rail=Color.gray,Lamp=Color.red,Unknown=true,Caption=tile?.Kind==PanelTileKind.Signal?signal?.DisplayTitle??tile.Reference:tile?.Kind==PanelTileKind.Switch?PointAssignments.Caption(desks,tile.Reference):tile?.Label??"",ShuntOnly=signal?.Kind==MarkerRecord.Shunt,Distant=signal?.Kind==MarkerRecord.Distant};}
            void Context(int x,int y,bool half) {
                var module=Hit(x,y);if(module==null||!Alive())return;SelectModule(module.Desk,false);masterLayoutPopup?.Dismiss();
                var canvas=root.GetComponentInParent<Canvas>()?.rootCanvas;if(canvas==null)return;string id=module.Desk;
                masterLayoutPopup=PopupMenu.PresentAt(canvas,Mouse.current?.position.ReadValue()??new Vector2(Screen.width/2f,Screen.height/2f),new List<MenuItem>{
                    MenuItem.Action(WindowText("Edit local diagram","Örtliches Gleisbild bearbeiten"),()=>Edit(id)),MenuItem.Action(WindowText("Unlink module","Modul lösen"),()=>Unlink(id))},"enusde.master.module");
            }
            view.Initialize(document,Read,(x,y,half)=>{var module=Hit(x,y);if(module!=null)SelectModule(module.Desk,false);},Alive,Context,
                v=>view.ZoomAt(v,view.WheelAnchor??viewport.TransformPoint(viewport.rect.center)),()=>null,Selection,true,false);
            view.raycastTarget=false;
            MasterLinkGraphic.Attach(view,desks,target,true);
            scroll.content=drawing;view.SetZoom(masterLayoutZoom);
            if(!masterLayoutFit)drawing.anchoredPosition=masterLayoutPosition;
            view.AttachScroll(scroll);scroll.horizontalScrollbar=WorkspaceBar(surface.Frame,false);scroll.verticalScrollbar=WorkspaceBar(surface.Frame,true);
            surface.View=view;surface.Scroll=scroll;
            surface.RestoreView=()=>{if(Alive()){drawing.anchoredPosition=masterLayoutPosition;view.Refresh();}};
            surface.SetInitialView(masterLayoutFit);masterLayoutFit=false;
            var input=WorkspaceSurface.Rect(viewport,"Module input",Color.clear);WorkspaceSurface.Fill(input);
            var drag=input.gameObject.AddComponent<MasterModuleDrag>();drag.View=view;drag.Scroll=scroll;drag.Find=Hit;drag.Alive=()=>Alive()&&Entry.Shared.ConfigurationVersion==version;drag.Local=id=>desks.Desks.FirstOrDefault(d=>d.Id==id)?.Panel;
            drag.MovingModules=()=>masterLayoutMoving;
            drag.Commit=(id,x,y)=>Act(()=>{Check();SaveAutomation(d=>MasterDiagram.Move(d,target,id,x,y));masterLayoutModule=id;masterLayoutMessage=WindowText("Module position applied.","Modulposition übernommen.");Refresh();});
            surface.AddModes(moving=>{
                if(!Alive()||masterLayoutMoving==moving)return;
                drag.CancelGesture();
                scroll.StopMovement();
                masterLayoutMoving=moving;
                masterLayoutMessage=null;
                surface.ShowMode(moving);
            });
            surface.ShowMode(masterLayoutMoving);
        }
    }
}
