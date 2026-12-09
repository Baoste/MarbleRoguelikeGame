function OnContact(api)
    if api.Impact ~= nil then api:TryDamageShell(api.ShellRemaining) end
end
