# Stores the live database's address where the site, the import and the migrations read it.
# Paste the postgresql:// address from Neon when asked. It is not shown or written to disk.
param([securestring]$Address = (Read-Host "Neon connection string (postgresql://...)" -AsSecureString), [switch]$CheckOnly)
$ErrorActionPreference = "Stop"

$text = [Net.NetworkCredential]::new("", $Address).Password.Trim().Trim("'", '"')
if ($text -notmatch "^postgres(ql)?://[^:/@]+:[^@]+@[^/]+/[^?]+") {
    throw "That is not a full postgresql:// address. In Neon, press Connect and copy the connection string with the password shown."
}
$uri = [Uri]$text
$user, $password = $uri.UserInfo.Split(":", 2) | ForEach-Object { [Uri]::UnescapeDataString($_) }
$server = $uri.Host -replace "-pooler\.", "." # the importer's lock does not work through Neon's pooler
$database = $uri.AbsolutePath.Trim("/")
# The closing semicolon keeps the line break that PowerShell adds out of the last value.
$value = "Host=$server;Database=$database;Username=$user;Password='$($password.Replace("'", "''"))';SSL Mode=VerifyFull;"

if ($CheckOnly) { return $value -replace "Password='.*?';SSL", "Password=(hidden);SSL" }

$value | gh secret set DATABASE_URL -R GalRadia/ZolKan
if ($LASTEXITCODE) { throw "GitHub did not accept the secret." }
$value | gcloud.cmd secrets versions add database-url --project zolkan-app --data-file=-
if ($LASTEXITCODE) { throw "Google Cloud did not accept the secret." }
"Stored for the site and the daily import."
