-- Value is the retained fraction; Strength is the number of scrap units returned.
function OnContact(api)
    if api.Impact == nil or api.Parameter < 0 or api.Parameter > 1 or api.Strength < 1 then return end
    if api:BlockRewardWithShell() then return end
    if not api:Visit(0, 0) then return end

    local before = api.Value
    local retained = before * api.Parameter
    if retained ~= before then api:SetCurrent("BALL_BASE_VALUE", retained) end
    local credited = api:AddBiomassScrap(api.Strength)
    if api.Value ~= before or credited > 0 then api:TryUse() end
end
