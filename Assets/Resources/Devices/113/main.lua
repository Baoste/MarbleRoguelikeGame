function OnContact(a)
    if a:BlockRewardWithShell() or not a:Visit(0, 1) or not a:TryUse() then return end
    a:MultiplyScore(a.ScoreMultiplier)
end
