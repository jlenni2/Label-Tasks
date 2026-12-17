using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.Runtime;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Core.Application;

[assembly: ExtensionApplication(typeof(FeatureLineSpotLabels.PluginEntry))]

namespace FeatureLineSpotLabels
{
    // EDU: AutoCAD calls Initialize once when the DLL loads and Terminate when AutoCAD closes.
    // It's the place for one-time setup such as hooking up events.
    public class PluginEntry : IExtensionApplication
    {
        public void Initialize()
        {
            DocumentCollection documents = AcApp.DocumentManager;

            // Co-selection is per drawing: hook every drawing already open, and every one opened later.
            foreach (Document doc in documents)
                CoSelection.Attach(doc);
            // EDU: "(sender, e) => ..." is a lambda: a small unnamed method written inline, here used as
            // the event handler. "e.Document" is the drawing that was just created or is closing.
            documents.DocumentCreated += (sender, e) => CoSelection.Attach(e.Document);
            documents.DocumentToBeDestroyed += (sender, e) => CoSelection.Detach(e.Document);

            // At startup there may be no open drawing yet, hence the "?" null checks.
            documents.MdiActiveDocument?.Editor
                .WriteMessage("\nFeature line spot labels loaded: FLSPOT, FLSPOTSTYLE, FLSPOTMARKER, FLSPOTSYNC.");
        }

        public void Terminate()
        {
        }
    }
}
