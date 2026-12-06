param(
    [Parameter(Mandatory=$true)][string]$Target,
    [ValidateRange(10,600)][int]$Samples=120,
    [ValidateRange(100,5000)][int]$IntervalMs=500,
    [string]$CsvPath
)
$ErrorActionPreference='Stop'
$ping=[System.Net.NetworkInformation.Ping]::new()
$rows=[System.Collections.Generic.List[object]]::new()
try {
    for($i=0;$i -lt $Samples;$i++){
        try {
            $reply=$ping.Send($Target,1000)
            $ok=$reply.Status -eq 'Success'
            $rtt=if($ok){[double]$reply.RoundtripTime}else{$null}
        } catch {$ok=$false;$rtt=$null}
        $rows.Add([pscustomobject]@{Time=[DateTimeOffset]::UtcNow.ToString('o');Success=$ok;RttMs=$rtt})
        if($i -lt $Samples-1){Start-Sleep -Milliseconds $IntervalMs}
    }
} finally {$ping.Dispose()}
$valid=@($rows | Where-Object Success | ForEach-Object RttMs | Sort-Object)
function Percentile([double]$p) {
    if($valid.Count -eq 0){return $null}
    return $valid[[Math]::Max(0,[int][Math]::Ceiling($p*$valid.Count)-1)]
}
if($CsvPath){$rows | Export-Csv -LiteralPath $CsvPath -NoTypeInformation}
[pscustomobject]@{
    Target=$Target; Samples=$Samples; Success=$valid.Count
    LossPercent=[Math]::Round(100*($Samples-$valid.Count)/$Samples,2)
    P50Ms=(Percentile 0.50);P95Ms=(Percentile 0.95);P99Ms=(Percentile 0.99)
    Note='ICMP proxy only; does not measure game protocol RTT or game packet loss.'
}
