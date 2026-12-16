. "$PSScriptRoot/test-wallet.ps1"
$url="http://127.0.0.1:5378"
$env:STARLIGHT_NAT_PORT="5379"
$owner=@{name='admin';password=[guid]::NewGuid().ToString('N')}
$player=@{name='TestPlayer';password=[guid]::NewGuid().ToString('N')}
function Invoke-PlayerChange($action,$value='', $reason='', $hours=0) {
    $change=@{id=$b.id;action=$action;value=$value;reason=$reason;hours=$hours;revision=$script:view.revision;requestId=[guid]::NewGuid().ToString()}
    $response=Invoke-WalletTest admin/action $admin.token $change
    $script:view=$response.player
    $null=Invoke-WalletTest admin/action $admin.token $change 409
    return $response
}
function New-PanelSession {
    $pair=Invoke-WalletTest wallet/panel $a.token @{}
    $script:admin=Invoke-WalletTest promos/pair $null $pair
    $script:view=Invoke-WalletTest admin/player $admin.token @{id=$b.id}
}
function Connect-TestPlayer {
    $script:b=Invoke-WalletTest auth/login $null $player
    Assert-Wallet ($b.id -eq $permanentId) 'stable ID'
}
try {
    Start-WalletFixture
    $a=Invoke-WalletTest auth/register $null $owner
    $b=Invoke-WalletTest auth/register $null $player
    $permanentId=$b.id
    Stop-WalletFixture
    $data=Get-Content -LiteralPath $env:STARLIGHT_DATA -Raw
    $data.Replace($a.id,'3c065030aadb458a8e0d86911087d8fa') | Set-Content -LiteralPath $env:STARLIGHT_DATA
    Start-WalletFixture
    $a=Invoke-WalletTest auth/login $null $owner
    Connect-TestPlayer
    New-PanelSession
    $null=Invoke-WalletTest admin/player $null @{id=$b.id} 401
    $null=Invoke-WalletTest admin/player $a.token @{id=$b.id} 403
    $null=Invoke-WalletTest admin/player $b.token @{id=$b.id} 403
    $null=Invoke-WalletTest admin/player $admin.token @{id=$a.id} 400
    $null=Invoke-WalletTest admin/player $admin.token @{id=$b.name} 404
    $bad=@{action='ban';id=$b.id;requestId=[guid]::NewGuid().ToString();revision=$view.revision}
    $null=Invoke-WalletTest admin/action $b.token $bad 403
    $null=Invoke-WalletTest admin/action $admin.token $bad 400
    $bad.action='rename';$bad.value='ADMIN'
    $null=Invoke-WalletTest admin/action $admin.token $bad 400
    $bad.action='rubies';$bad.value='-5'
    $null=Invoke-WalletTest admin/action $admin.token $bad 400
    Assert-Wallet ($view.id -eq $b.id -and !$view.blocked -and $null -eq $view.Hash) 'paired owner only, no credentials exposed'
    $null=Invoke-PlayerChange 'rubies' '1200000000000000000009'
    $null=Invoke-PlayerChange 'rubies' '7'
    foreach($kind in 'common','epic','legend') { $null=Invoke-PlayerChange $kind '2' }
    $wallet=Invoke-WalletTest wallet $b.token
    Assert-Wallet ($wallet.balance -eq '1200000000000000000016' -and $wallet.benefits.common -eq 2 -and $wallet.benefits.epic -eq 2 -and $wallet.benefits.legend -eq 2) 'additive rewards, duplicate requests rejected'
    $ticket=Invoke-WalletTest auth/device $b.token @{}
    $socket=[Net.WebSockets.ClientWebSocket]::new()
    $socket.Options.SetRequestHeader("Authorization","Bearer "+$b.token)
    $ct=[Threading.CancellationTokenSource]::new(12000)
    $socket.ConnectAsync([uri]($url.Replace('http:', 'ws:')+'/hub'),$ct.Token).GetAwaiter().GetResult()
    $hello=[Text.Encoding]::UTF8.GetBytes('{"protocol":"json","version":1}'+[char]30)
    $socket.SendAsync([ArraySegment[byte]]::new($hello),[Net.WebSockets.WebSocketMessageType]::Text,$true,$ct.Token).GetAwaiter().GetResult()
    $buf=[ArraySegment[byte]]::new([byte[]]::new(4096))
    $null=$socket.ReceiveAsync($buf,$ct.Token).GetAwaiter().GetResult()
    # Keep the first socket open after logout and establish another session on the same ID.
    $null=Invoke-WalletTest auth/logout $b.token @{} 204
    Connect-TestPlayer
    $null=Invoke-PlayerChange kick '' 'test kick'
    try { while($socket.State -eq 'Open'){ $null=$socket.ReceiveAsync($buf,$ct.Token).GetAwaiter().GetResult() } } catch {}
    Assert-Wallet (!$ct.IsCancellationRequested -and $socket.State -ne 'Open') 'kick disconnects live SignalR'
    $socket.Dispose();$ct.Dispose()
    $null=Invoke-WalletTest wallet $b.token $null 401
    $null=Invoke-WalletTest auth/resume $ticket.secret @{id=$b.id} 401
    Connect-TestPlayer
    $null=Invoke-PlayerChange ban '' 'test copyright' 24
    Assert-Wallet ($view.blocked -and $view.until -and $view.reason -eq 'test copyright') 'timed ban'
    $null=Invoke-WalletTest auth/login $null @{name=$player.name;password='wrong'} 401
    $blocked=Invoke-WalletTest auth/login $null $player 403
    Assert-Wallet ($blocked.error -match 'test copyright') 'correct password receives ban reason'
    Stop-WalletFixture
    Start-WalletFixture
    $a=Invoke-WalletTest auth/login $null $owner
    New-PanelSession
    $blocked=Invoke-WalletTest auth/login $null $player 403
    Assert-Wallet ($blocked.error -match 'test copyright') 'correct password receives ban reason'
    Assert-Wallet ($view.blocked -and $view.balance -eq $wallet.balance) 'ban and wallet persist'
    $null=Invoke-PlayerChange unban
    Connect-TestPlayer
    $null=Invoke-PlayerChange rename 'Renamed161'
    $null=Invoke-WalletTest auth/login $null $player 401
    $player.name='Renamed161'
    Connect-TestPlayer
    $one=Invoke-PlayerChange reset
    $pass=[guid]::NewGuid().ToString('N')
    $reset=@{id=$b.id;code=$one.resetCode;password=$pass}
    $null=Invoke-WalletTest auth/reset $null $reset 204
    $null=Invoke-WalletTest auth/reset $null $reset 400
    $null=Invoke-WalletTest wallet $b.token $null 401
    $null=Invoke-WalletTest auth/login $null $player 401
    $player.password=$pass
    Connect-TestPlayer
    $view=Invoke-WalletTest admin/player $admin.token @{id=$b.id}
    Assert-Wallet ($view.history[0].action -eq 'password' -and $view.name -eq $player.name -and $view.balance -eq $wallet.balance) 'reset once and preserve ID, ledger, audit trail'
    $null=Invoke-WalletTest promos/close $admin.token @{} 204
    $null=Invoke-WalletTest admin/player $admin.token @{id=$b.id} 401
} finally {Stop-WalletFixture}
