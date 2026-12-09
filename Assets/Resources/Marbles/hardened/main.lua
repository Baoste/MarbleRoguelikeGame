local HIT_FLASH_SECONDS = 0.14
local BREAK_BURST_SECONDS = 0.26

-- The standard six-point shell opens its first gap at four and its larger gap at two.
local function crackStage(initial, remaining)
    if initial <= 0 or remaining <= 0 then return 0 end
    local damage = 1 - remaining / initial
    if damage >= 0.63 then return 3 end
    if damage >= 0.30 then return 2 end
    if damage >= 0.10 then return 1 end
    return 0
end

function OnSpawn(typeId, x, y, z, initial, previous, remaining)
    return crackStage(initial, remaining)
end

function OnShellChanged(typeId, x, y, z, initial, previous, remaining)
    return crackStage(initial, remaining), remaining > 0 and HIT_FLASH_SECONDS or 0
end

function OnShellBroken()
    return BREAK_BURST_SECONDS
end
