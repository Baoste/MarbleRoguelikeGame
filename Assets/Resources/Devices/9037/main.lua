local MIN_EXIT_SPEED = 3
local MAX_EXIT_SPEED = 10

function OnContact(api)
    local hit = api.Impact
    if hit == nil then return end

    local motion = api.Motion
    local up = motion.Source.Up
    local vectors = api.Vectors
    local incoming = vectors:ProjectOnPlane(hit.IncomingVelocity, up)
    local normal = vectors:Normalize(vectors:ProjectOnPlane(hit.Normal, up))
    if vectors:Dot(incoming, normal) >= 0 then return end

    local reflected = vectors:Normalize(vectors:Reflect(incoming, normal))
    if reflected.sqrMagnitude == 0 then return end
    local speed = math.min(MAX_EXIT_SPEED, api:Get("BALL_MAX_SPEED"),
        math.max(MIN_EXIT_SPEED, incoming.magnitude * api.Parameter))
    local outgoing = reflected * speed
    if (outgoing - motion.Velocity).sqrMagnitude < 0.000001 then return end

    if api:TryPrepareTrigger() and motion:TrySetVelocity(outgoing) then
        api:TryUse()
    end
end
