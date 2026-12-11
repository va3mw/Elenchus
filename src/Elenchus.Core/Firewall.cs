namespace Elenchus;

/// The PowerShell that lets the radio's UDP packets reach this program. It needs administrator
/// rights, so the screen runs it through the normal Windows permission prompt.
public static class Firewall
{
    public const int NoPrivateNetwork = 2;

    /// A PowerShell single-quoted string. Doubling quotes keeps any folder name inside it.
    public static string Quoted(string text)
    {
        foreach (var quote in new[] { "'", "\u2018", "\u2019", "\u201A", "\u201B" })
            text = text.Replace(quote, quote + quote);
        return $"'{text}'";
    }

    /// Replaces any inbound rules for this exact program (including a Block rule left by a
    /// dismissed prompt) with one allow rule. Exit codes: 0 done, 1 failed, 2 done but every
    /// network is set to Public, where the rule does not apply.
    public static string Script(string programPath)
    {
        return string.Join("; ",
            "$ErrorActionPreference = 'Stop'",
            "try { " + string.Join("; ",
                $"$program = {Quoted(programPath)}",
                "Get-NetFirewallApplicationFilter | Where-Object { $_.Program -eq $program } | Get-NetFirewallRule | Where-Object { $_.Direction -eq 'Inbound' } | Remove-NetFirewallRule",
                "New-NetFirewallRule -DisplayName 'Elenchus' -Direction Inbound -Program $program -Protocol UDP -Action Allow -Profile Private,Domain | Out-Null",
                $"if (-not (Get-NetConnectionProfile | Where-Object {{ $_.NetworkCategory -ne 'Public' }})) {{ exit {NoPrivateNetwork} }}",
                "exit 0") + " } catch { exit 1 }");
    }
}
