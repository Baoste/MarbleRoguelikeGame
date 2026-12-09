local TRAIL_SECONDS = 0.095
local MIN_EMIT_SPEED = 0.35
local SHORT_TRAIL_SECONDS = 0.052
local SHORT_TRAIL_HOLD = 0.65

function OnSpawn()
    return TRAIL_SECONDS, MIN_EMIT_SPEED
end

function OnPassiveBounceChanged(typeId, remainingSeconds)
    return SHORT_TRAIL_SECONDS, SHORT_TRAIL_HOLD
end
