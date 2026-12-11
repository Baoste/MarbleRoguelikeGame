-- Value is scrap per activation. Strength is the capacity for contacts in that activation.
local batchRound, batchTime, purified

function OnContact(api)
    if api.MarbleTypeId ~= "corrupted" or api.LinkKey ~= 0 then return end
    local capacity = math.floor(api.Strength)
    if capacity < 1 then return end

    if batchRound ~= api.RoundId or batchTime ~= api.Time then
        batchRound, batchTime, purified = api.RoundId, api.Time, 0
    end
    local newBatch = purified == 0 or purified >= capacity
    if newBatch and api.RemainingDurability == 0 then return end

    -- Restore the ordinary type before paying for this effect.
    if not api:TryResetMarbleType() then return end
    if newBatch then
        if not api:TryUse() then return end
        purified = 0
        api:AddBiomassScrap(api.Parameter)
        api:TryKeepActive(0.24)
        local source = api.Motion.Source
        api:TrySpawnVisual("PurificationFeedback", source.Position + source.Up * 0.65, 0.22)
    end
    purified = purified + 1
end
