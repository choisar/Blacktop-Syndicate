using Blacktop.Core.Math;

namespace Blacktop.Core.Physics
{
    public readonly struct PointForceCommand
    {
        public readonly Vec3 WorldApplicationPoint;
        public readonly Vec3 WorldForceNewton;

        public PointForceCommand(in Vec3 worldApplicationPoint, in Vec3 worldForceNewton)
        {
            WorldApplicationPoint = worldApplicationPoint;
            WorldForceNewton = worldForceNewton;
        }
    }

    /// <summary>
    /// Extensible hook for external tension/gadget attachments (harpoons, winches, towing tethers) per PHYS-01.
    /// Phase 1 exposes the integration slot without requiring solver rewrites when Phase 2 gadgets arrive.
    /// </summary>
    public interface IExternalForceSource
    {
        string SourceId { get; }
        bool IsActive { get; }
        bool TryComputeForce(in VehiclePhysicalState state, double fixedDt, out PointForceCommand command);
    }
}
