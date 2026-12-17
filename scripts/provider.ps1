# An example provider script for Programmable Tooltip on Windows.
#
# Copy this file to %USERPROFILE%\.programmable-tooltip\provider.ps1, or install it from the tray menu.
# It works with Windows PowerShell 5.1, which comes with Windows, and with PowerShell 7.
#
# Tip runs it as:   provider.ps1 <selected-text> --bundle-identifier <app.exe>
# and, for an execute item, with only that item's args.

# Print UTF-8, so text such as an emoji reaches Tip intact.
[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding $false

function Write-Tips($items) {
    ConvertTo-Json -InputObject @($items) -Compress -Depth 5
}

function Get-TimeTips([string]$text) {
    $number = $text.Trim('"').Replace(',', '')
    if ($number -notmatch '^[0-9]+(\.[0-9]+)?$') { return @() }

    $seconds = [double]$number
    if ($seconds -ge 1000000000000) { $seconds = $seconds / 1000 }
    if ($seconds -gt 253402300799) { return @() }

    $time = [DateTimeOffset]::FromUnixTimeMilliseconds([long]($seconds * 1000))
    $format = 'd MMM yyyy HH:mm:ss.fff'
    @(
        [ordered]@{ type = 'text'; value = $time.UtcDateTime.ToString($format) + ' UTC' },
        [ordered]@{ type = 'text'; value = $time.ToLocalTime().ToString($format + ' (zzz)') }
    )
}

function Get-JiraTips([string]$text) {
    if ($text -notmatch '^[A-Za-z]+-[0-9]+$') { return @() }
    @([ordered]@{ type = 'url'; label = 'Open JIRA'; value = "https://youtrack.jetbrains.com/issue/$text" })
}

function Get-SearchTips([string]$text) {
    @([ordered]@{
        type = 'url'
        label = 'Search on Google'
        value = 'https://google.com/search?q=' + [Uri]::EscapeDataString($text)
    })
}

function Get-Base64Tips([string]$text) {
    $items = @([ordered]@{
        type = 'text'
        label = 'Copy BASE64 to clipboard'
        value = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($text))
    })

    if ($text -match '^[A-Za-z0-9+/]+={0,2}$' -and $text.Length % 4 -eq 0) {
        try {
            $decoded = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($text))
            $items += [ordered]@{ type = 'text'; label = 'Decode BASE64 and copy to clipboard'; value = $decoded }
        } catch {
            # Not base64 after all.
        }
    }

    $items
}

function Get-CountTips([string]$text) {
    @(
        [ordered]@{ type = 'text'; label = "Text length: $($text.Length)"; value = "$($text.Length)" },
        # An execute item: Tip runs this script again with these args when you pick it.
        [ordered]@{ type = 'execute'; label = 'Count words'; args = @('--count-words', $text) }
    )
}

if ($args[0] -eq '--count-words') {
    # The second run of the "Count words" item.
    $count = @($args[1] -split '\s+' | Where-Object { $_ -ne '' }).Count
    Write-Tips @([ordered]@{ type = 'text'; label = "$count words"; value = "$count" })
    exit 0
}

$text = "$($args[0])".Trim()
$app = $args[2]  # e.g. chrome.exe. Use it to show different tips in different apps.

$items = @(
    Get-TimeTips $text
    Get-JiraTips $text
    Get-SearchTips $text
    Get-Base64Tips $text
    Get-CountTips $text
)

Write-Tips $items
