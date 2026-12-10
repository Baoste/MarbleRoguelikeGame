-- Number probabilities and settlement rewards are Lua policy, not engine device IDs.
local blockedRetrySeconds = 2
local colors = {
    {1,.78,.1}, {.1,.3,.9}, {.9,.1,.12}, {.55,.15,.8},
    {1,.4,.05}, {.1,.65,.25}, {.5,.07,.12}, {.035,.035,.035}
}
local function status(api)
    if api.HeldCount > 0 then api:SetStatus("台球 · 吞入中")
    elseif api:GetRoundValue("readyAt") > api.Time then
        api:SetStatus(string.format("台球 · 冷却 %.1fs", api:GetRoundValue("readyAt") - api.Time))
    else api:SetStatus("台球 · 等待入球") end
end
function OnTick(api) status(api) end
function OnContact(api)
    if api.LinkKey ~= 0 or api.HeldCount > 0 or api:GetRoundValue("readyAt") > api.Time + 0.0000001 then return end
    if not api:Visit(0, 0) or not api.Motion:TryHold(api.Parameter) then return end
    api:SetRoundValue("releaseRetryUntil", api.Time + api.Parameter + blockedRetrySeconds)
    local number = api:Roll(.2) and 8 or math.floor(api:RandomRange(1, 8))
    local c = colors[number]
    api:SetScoreRushContribution(number == 8 and -100 or number * 10)
    api:SetAppearance(tostring(number), c[1], c[2], c[3])
    api.Motion:TrySetHeldVisible(false)
    status(api)
end
function OnHoldEnd(api)
    local serial = api:GetRoundValue("releases") + 1
    local key = "release:" .. serial
    if not api:CanUseOnce(key) then status(api); return end
    local motion, source = api.Motion, api.Motion.Source
    local speed = math.max(api.Strength, api.Hold.EntrySpeed)
    local released = motion:TryLaunch(source, source.Down, speed)
    if not released then
        local remaining = api:GetRoundValue("releaseRetryUntil") - api.Time
        if remaining > 0.0000001 and motion:TryHold(math.min(api.Parameter, remaining)) then
            motion:TrySetHeldVisible(false)
            return
        end
        released = motion:TrySetVelocity(source.Down * speed)
    end
    if released and api:TryUseOnce(key) then
        api:SetRoundValue("releases", serial)
        api:SetRoundValue("readyAt", api.Time + api.Range)
    end
    status(api)
end
