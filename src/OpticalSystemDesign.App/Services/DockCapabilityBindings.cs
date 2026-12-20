using Dock.Model.Core;

namespace OpticalSystemDesign.App.Services;

internal static class DockCapabilityBindings
{
    internal static void Initialize(IDockable item)
    {
        // Dock Fluent binds to nested Can* properties, even when the model omits
        // its optional policies. Null flags keep Dock's normal inheritance.
        item.DockCapabilityOverrides ??= new DockCapabilityOverrides();
        if (item is IDock dock)
            dock.DockCapabilityPolicy ??= new DockCapabilityPolicy();
    }
}
