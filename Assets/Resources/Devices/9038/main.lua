local BOUNCE_RECOVERY = 0.65
local RECOVERY_SECONDS = 0.75

function OnContact(api)
    if api.Impact == nil then return end

    local motion = api.Motion
    local down = motion.Source.Down
    local velocity = motion.Velocity
    local fallingSpeed = api.Vectors:Dot(velocity, down)
    local retainedFraction = math.max(0, math.min(1, api.Parameter))
    local removedSpeed = fallingSpeed * (1 - retainedFraction)
    if fallingSpeed <= 0 or removedSpeed <= 0.001 then return end

    if not api:TryPrepareTrigger() or not motion:TrySetVelocity(velocity - down * removedSpeed) then return end
    api:TryUse()

    local baseScale = motion.BasePassiveBounceScale
    if baseScale < 1 then
        motion:TrySetPassiveBounceScale(baseScale + (1 - baseScale) * BOUNCE_RECOVERY, RECOVERY_SECONDS)
    end
end
