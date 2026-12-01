using UI;
using UI.Builder;
using UnityEngine;
using UnityEngine.UI;

namespace EnusDE.Signaltechnik {
    internal static class ContextHelp {
        internal static void AddContextHelp(this UIPanelBuilder panel,string title,string explanation) {
            var row=panel.HStack(c=>c.AddLabel(title));
            var target=WorkspaceSurface.Rect(row,"Context help",Color.clear);
            var size=target.gameObject.AddComponent<LayoutElement>();
            size.minWidth=size.preferredWidth=24;
            size.minHeight=size.preferredHeight=24;
            WorkspaceIcon.Attach(target,"HELP",20,0);
            target.Tooltip(title,explanation);
        }
    }
}
