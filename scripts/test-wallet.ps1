# Standalone, isolated wallet tests. No production services, credentials or data.
$ErrorActionPreference = 'Stop'
Set-Location (Split-Path $PSScriptRoot -Parent)
$dotnet = (Get-Command dotnet).Source
$root = New-Item -ItemType Directory -Path ("artifacts/wallet-" + [guid]::NewGuid().ToString("N"))
$env:STARLIGHT_DATA = Join-Path $root.FullName "users.json"
$env:STARLIGHT_DATABASE_URL = ""
$env:STARLIGHT_REQUIRE_DATABASE = "false"
$env:STARLIGHT_NAT_PORT = "5289"
$url = "http://127.0.0.1:5288"
function Start-WalletFixture {
    $script:proc = Start-Process $dotnet -ArgumentList @('src/Starlight.Server/bin/Release/net8.0/Starlight.Server.dll','--urls',$url) -WindowStyle Hidden -PassThru -RedirectStandardOutput "$root/server.log" -RedirectStandardError "$root/error.log"
    for($i=0;$i -lt 50;$i++){
        if ($proc.HasExited) { throw 'Isolated server stopped' }
        try { if((Invoke-RestMethod "$url/health").status -eq 'ok'){return} } catch {}
        Start-Sleep -Milliseconds 200
    }
    throw 'Server did not start'
}
function Stop-WalletFixture {
    if ($proc -and !$proc.HasExited) { Stop-Process -Id $proc.Id; $proc.WaitForExit() }
}
function Assert-Wallet($condition, $label) {
    if (!$condition) {throw "FAIL $label"}
    Write-Output "PASS $label"
}
function Invoke-WalletTest($path, $token, $data, $code=200){
    $argsForHttp=@{Uri="$url/$path";SkipHttpErrorCheck=$true;StatusCodeVariable='httpCode';MaximumRedirection=0}
    if ($token) {$argsForHttp.Headers=@{Authorization="Bearer $token"}}
    if ($null -ne $data) {$argsForHttp.Method='Post';$argsForHttp.Body=($data|ConvertTo-Json -Compress);$argsForHttp.ContentType='application/json'}
    $response=Invoke-RestMethod @argsForHttp
    if ($httpCode -ne $code) {throw "$path returned $httpCode, expected $code"}
    return $response
}
$owner=@{name='admin';password=[guid]::NewGuid().ToString('N')}
$player=@{name='TestPlayer';password=[guid]::NewGuid().ToString('N')}
try {
    Start-WalletFixture
    $a=Invoke-WalletTest auth/register $null $owner
    $b=Invoke-WalletTest auth/register $null $player
    $null=Invoke-WalletTest wallet $null $null 401
    $balance=Invoke-WalletTest wallet $a.token
    Assert-Wallet (!$balance.canGrant -and $balance.balance -eq '0') 'same nickname without owner ID has no authority'
    $credit=@{recipient=$b.id; amount="123456789012345678901234567890"; requestId=[guid]::NewGuid().ToString()}
    $null=Invoke-WalletTest wallet/grant $a.token $credit 403
    Stop-WalletFixture

    # Give only our local test fixture the known owner ID.
    $data=Get-Content -LiteralPath $env:STARLIGHT_DATA -Raw
    $data.Replace($a.id,'3c065030aadb458a8e0d86911087d8fa') | Set-Content -LiteralPath $env:STARLIGHT_DATA
    Start-WalletFixture
    $a=Invoke-WalletTest auth/login $null $owner
    $b=Invoke-WalletTest auth/login $null $player
    Assert-Wallet (Invoke-WalletTest wallet $a.token).canGrant 'owner recognized'
    $null=Invoke-WalletTest wallet/grant $b.token $credit 403
    $null=Invoke-WalletTest wallet/player?query=admin $b.token $null 403
    $null=Invoke-WalletTest wallet/player?query=Test $a.token $null 404
    Assert-Wallet ((Invoke-WalletTest wallet/player?query=testplayer $a.token).id -eq $b.id) 'exact nickname'
    Assert-Wallet ((Invoke-WalletTest "wallet/player?query=$($b.id)" $a.token).id -eq $b.id) 'exact ID'
    foreach ($bad in @('0','-1','0.5','1e9','+42','')) {
        $invalid=$credit.Clone(); $invalid.amount=$bad
        $null=Invoke-WalletTest wallet/grant $a.token $invalid 400
    }
    Assert-Wallet ((Invoke-WalletTest wallet $b.token).balance -eq '0') 'invalid grants rejected'
    $accepted=Invoke-WalletTest wallet/grant $a.token $credit
    Assert-Wallet ($accepted.balance -eq $credit.amount -and !$accepted.repeated) 'large exact grant'
    $duplicate=Invoke-WalletTest wallet/grant $a.token $credit
    Assert-Wallet ($duplicate.balance -eq $credit.amount -and $duplicate.repeated) 'no double grant'
    $credit.amount='1'
    $null=Invoke-WalletTest wallet/grant $a.token $credit 409
    $credit.requestId=[guid]::NewGuid().ToString()
    $null=Invoke-WalletTest wallet/grant $a.token $credit
    $null=Invoke-WalletTest auth/logout $a.token @{} 204
    $null=Invoke-WalletTest wallet/grant $a.token $credit 401
    Stop-WalletFixture
    Start-WalletFixture
    $b=Invoke-WalletTest auth/login $null $player
    Assert-Wallet ((Invoke-WalletTest wallet $b.token).balance -eq '123456789012345678901234567891') 'durable balance after service restart'
} finally { Stop-WalletFixture }
