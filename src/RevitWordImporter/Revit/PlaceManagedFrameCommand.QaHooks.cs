using System;

namespace RevitWordImporter.Revit
{
    public sealed partial class PlaceManagedFrameCommand
    {
        /// <summary>
        /// QA-only seam, null in normal operation, invoked inside the render
        /// transaction after the render and before the baseline write. Fixtures set
        /// it to drive the (e2) failure shape through the shipped path and always
        /// clear it in a finally block.
        /// </summary>
        internal static Action RenderFailureInjectionHook { get; set; }

        static partial void OnRenderedBeforeBaseline()
        {
            if (RenderFailureInjectionHook != null)
            {
                RenderFailureInjectionHook();
            }
        }
    }
}
