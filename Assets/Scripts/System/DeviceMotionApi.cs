using Unity.Entities;
using UnityEngine;
using UnityEngine.Scripting;

namespace MarblesECS
{
    /// <summary>Composable motion commands for the current device callback. Coordinates are world space.</summary>
    [Preserve]
    public sealed class DeviceMotionApi
    {
        private readonly DeviceContactContext owner;
        private readonly Entity ball, device;
        private readonly DeviceEndpoint source;
        internal DeviceMotionApi(DeviceContactContext owner, Entity ball, Entity device, int instanceId, DevicePose pose)
        {
            this.owner = owner; this.ball = ball; this.device = device;
            source = new DeviceEndpoint(this, instanceId, pose);
        }
        internal SimulationContext Context => owner.Context;
        public Vector3 Position => Context.Manager.GetComponentData<Transform3D>(ball).Position;
        public Vector3 Velocity => Context.Manager.GetComponentData<Motion3D>(ball).LinearVelocity;
        public float Speed => Velocity.magnitude;
        public DeviceEndpoint Source { get { _ = Context; return source; } }

        /// <summary>Only placed devices in this simulation can be destinations.</summary>
        public DeviceEndpoint FindDevice(int instanceId)
        {
            var c = Context;
            return c.TryGetDevice(instanceId, out _, out var device) ? FindEndpoint(c, device) : null;
        }
        public DeviceEndpoint FindPartner()
        {
            var c = Context;
            var current = c.Manager.GetComponentData<OwnedDeviceData>(device);
            if (current.PairId == 0) return null;
            using var devices = c.OrderedDevices();
            foreach (var member in devices.Items)
            {
                if (member.Key == current.InstanceId || !c.IsDeviceEntity(member.Value)) continue;
                var other = c.Manager.GetComponentData<OwnedDeviceData>(member.Value);
                if (other.InstanceId != member.Key || other.PairId != current.PairId) continue;
                var endpoint = FindEndpoint(c, other);
                if (endpoint != null) return endpoint;
            }
            return null;
        }

        private DeviceEndpoint FindEndpoint(SimulationContext c, OwnedDeviceData device) =>
            DeviceDurabilitySystem.Available(c, device) && c.Physics is IMarblePhysicsCommands commands &&
            commands.TryGetDevicePose(device.InstanceId, out var pose) ? new DeviceEndpoint(this, device.InstanceId, pose) : null;
        /// <summary>Preserves linear speed (including zero) and uses the destination's facing.</summary>
        public bool TryTeleport(DeviceEndpoint destination)
        {
            _ = Context;
            return Owns(destination) && TryLaunch(destination, destination.Forward, Speed);
        }
        /// <summary>Places the ball outside the device and emits it along a world-space direction.</summary>
        public bool TryLaunch(DeviceEndpoint destination, Vector3 direction, float speed)
        {
            var c = Context;
            return owner.RecordEffect(Owns(destination) && BallInteractionSystem.Exit(c, ball, destination.Pose, direction, speed));
        }
        public bool TryMove(Vector3 position, Vector3 velocity) => owner.RecordEffect(BallInteractionSystem.Move(Context, ball, position, velocity));
        /// <summary>Changes only world position, with clearance checks, retaining the current velocity and spin.</summary>
        public bool TrySetPosition(Vector3 position) => TryMove(position, Velocity);
        public bool TrySetVelocity(Vector3 velocity) => owner.RecordEffect(BallInteractionSystem.SetVelocity(Context, ball, velocity));
        public bool TryScaleSpeed(float scale)
        {
            _ = Context;
            return BallInteractionSystem.Finite(scale) && scale >= 0 && TrySetVelocity(Velocity * scale);
        }
        /// <summary>Suspends in place for (0, 60] simulation seconds, restores motion, then invokes OnHoldEnd.</summary>
        public bool TryHold(float seconds) => owner.RecordEffect(HeldMotionSystem.Begin(Context, ball, source.InstanceId, owner.Contact, seconds));
        /// <summary>Changes only the display of this device's existing hold; restored before completion or cancellation.</summary>
        public bool TrySetHeldVisible(bool visible)
        {
            var c = Context;
            if (!c.Manager.HasComponent<HeldMotion>(ball) || c.Manager.GetComponentData<HeldMotion>(ball).SourceId != source.InstanceId ||
                !(c.Physics is IMarbleHeldVisibility presentation)) return false;
            var shot = c.Manager.GetComponentData<ShotOrigin>(ball);
            return presentation.TrySetHeldVisible(new MarbleKey(shot.RoundId, shot.SpawnSequence), visible);
        }
        /// <summary>Suspends until the owning device requests ReleaseHeld, or lifecycle cleanup cancels it.</summary>
        public bool TryHoldUntilReleased() => owner.RecordEffect(HeldMotionSystem.Begin(Context, ball, source.InstanceId, owner.Contact, 0, true));
        /// <summary>Temporarily scales gravity only; a new call replaces the previous scale and deadline.</summary>
        public bool TrySetGravityScale(float scale, float seconds, bool resetOnOtherDevice) =>
            owner.RecordEffect(TimedGravitySystem.Set(Context, ball, source.InstanceId, scale, seconds, resetOnOtherDevice));
        /// <summary>Removes the temporary scale, retaining current base gravity and unrelated modifiers.</summary>
        public bool TryClearGravityScale() => owner.RecordEffect(TimedGravitySystem.Clear(Context, ball));
        public float BasePassiveBounceScale => Context.Manager.GetComponentData<MarbleShell>(ball).PassiveBounceScale;
        /// <summary>Temporarily overrides the scale applied to combined passive bounce.</summary>
        public bool TrySetPassiveBounceScale(float scale, float seconds) =>
            owner.RecordEffect(TimedPassiveBounceSystem.Set(Context, ball, source.InstanceId, scale, seconds));
        private bool Owns(DeviceEndpoint endpoint) => endpoint != null && ReferenceEquals(endpoint.Owner, this);
    }

    /// <summary>Read-only device pose, valid only during the originating device callback.</summary>
    [Preserve]
    public sealed class DeviceEndpoint
    {
        internal readonly DeviceMotionApi Owner;
        private readonly int instanceId;
        private readonly DevicePose pose;
        internal DeviceEndpoint(DeviceMotionApi owner, int instanceId, DevicePose pose)
        { Owner = owner; this.instanceId = instanceId; this.pose = pose; }
        internal DevicePose Pose { get { _ = Owner.Context; return pose; } }
        public int InstanceId { get { _ = Owner.Context; return instanceId; } }
        public Vector3 Position => Pose.Position;
        public Vector3 Forward => Pose.Forward.normalized;
        public Vector3 Up => Pose.Up.normalized;
        public float Radius => Pose.Radius;
        public Vector3 Down => BallInteractionSystem.Down(Pose).normalized;
        /// <summary>Rotates a world-space direction around the device's Up axis, in degrees.</summary>
        public Vector3 Rotate(Vector3 direction, float degrees) => Quaternion.AngleAxis(degrees, Up) * direction;
    }
}
