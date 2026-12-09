local HIT_FLASH_SECONDS = 0.14
local BREAK_BURST_SECONDS = 0.26

local function crackStage(initial, remaining)
    if initial > 0 and remaining > 0 and 1 - remaining / initial >= 0.10 then return 1 end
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
