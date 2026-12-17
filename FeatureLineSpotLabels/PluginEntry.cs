using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.Runtime;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Core.Application;

[assembly: ExtensionApplication(typeof(FeatureLineSpotLabels.PluginEntry))]

namespace FeatureLineSpotLabels
{
    // EDU: AutoCAD calls Initialize once when the DLL loads and Terminate when AutoCAD closes.
    // It's the place for one-time setup such as registering event handlers.
    public class PluginEntry : IExtensionApplication
    {
        public void Initialize()
        {
            DocumentCollection documents = AcApp.DocumentManager;

            // At startup there may be no open drawing yet, hence the "?" null checks.
            documents.MdiActiveDocument?.Editor
                .WriteMessage("\nFeature line spot labels loaded: FLSPOT (P for the palette), FLSPOTSTYLE, FLSPOTMARKER, FLSPOTSYNC.");
        }

        public void Terminate()
        {
        }
    }
}
