function OnContact(a)
    if a:BlockRewardWithShell() or not a:Visit(0, 1) then return end
    if a:TryMultiplyScore(a.ScoreMultiplier) then a:TryUse() end
end
