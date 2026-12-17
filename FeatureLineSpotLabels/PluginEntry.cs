using Autodesk.AutoCAD.Runtime;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Core.Application;

[assembly: ExtensionApplication(typeof(FeatureLineSpotLabels.PluginEntry))]

namespace FeatureLineSpotLabels
{
    // EDU: AutoCAD calls Initialize once when the DLL loads and Terminate when AutoCAD closes.
    // It's the place for one-time setup such as hooking up events. Phase 1 only needs a load message.
    public class PluginEntry : IExtensionApplication
    {
        public void Initialize()
        {
            // At startup there may be no open drawing yet, hence the "?" null checks.
            AcApp.DocumentManager.MdiActiveDocument?.Editor
                .WriteMessage("\nFeature line spot labels loaded: FLSPOT, FLSPOTSYNC.");
        }

        public void Terminate()
        {
        }
    }
}
