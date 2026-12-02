<#
.SYNOPSIS
    Fetches the Bibles their rights holders publish under open terms (TSK-2143, TSK-2137): the Bíblia Bereia from its
    makers' site, four of Biblica's open texts, the Elberfelder of bibelkommentare.de and the public-domain Textbibel
    from eBible.org, each pinned by SHA-256 with its terms re-read, and installs a fifth of Biblica's, which only a
    person can download, from the archive they downloaded.

.DESCRIPTION
        BibliaBereia           bibliabereia.org  Bíblia Bereia (BEREIA), CC0 1.0, the archive of 2026-11-29
        BiblicaPortuguese2007  eBible poronbv    Biblica Open Nova Bíblia Viva 2007 (NBV2007), CC BY-SA 4.0
        BiblicaCzech2012       eBible ceslb      Biblica Open Slovo na cestu, Czech Living NT (SNC2012), CC BY-SA 4.0
        BiblicaSwahili2015     eBible swhonen    Biblica Open Kiswahili Contemporary Version (Neno) 2015 (NEN2015), CC BY-SA 4.0
        BiblicaTagalog2025     open.bible, by hand  Biblica Open Tagalog Contemporary Bible 2025 (ASD2025), CC BY-SA 4.0
        BiblicaPolish2016      eBible polsz      Biblica Open Polish Living New Testament 2016 (SZ2016), CC BY-SA 4.0
        ElberfelderBibelkommentare2019  eBible deuelbbk  Elberfelder Übersetzung, version of bibelkommentare.de (ELBBK2019), CC BY-NC-ND 4.0
        Textbibel1906          eBible deutkw     Textbibel of Kautzsch and Weizsäcker 1906 (TKW1906), public domain by age
        TamilOldVersion1957    GitHub tfbf       Tamil Sathiyavedam, the Bible Society of India and Ceylon's Old Version of 1957 (TAMOV1957),
                                                 public domain in India and the EU, typed by The Free Bible Foundation (MIT)

    The Tagalog has no copy a program may fetch: open.bible refuses programs and eBible does not carry it. Download
    its "PARATEXT (USFM)" archive of revision 2 from its page on open.bible in a browser and install it with
    -Only BiblicaTagalog2025 -From <the zip>; without -From the run refuses it and says where to download it.

    Biblica's own open.bible states the licence of its texts on each text's page (CC BY-SA 4.0) and is read
    again first; it has refused programs at times, and then the run says so and goes on, the reading of 2026-12-01
    or 2026-12-02 being quoted in Resources/<folder>/LICENCE.md. The Elberfelder's holder, Verbreitung des
    christlichen Glaubens e.V., states CC BY-NC-ND 4.0 on its page there and in the licence section of its own
    bibelkommentare.de, and both are read again the same way. The Textbibel is public domain by age and has no holder
    to read; eBible's statements and its catalogue row are read. Its downloads are behind a form, so eBible's copy of the same
    editions is taken, with eBible's copyright page, its catalogue row and the copy of the page inside the archive
    read again before anything is installed. The Tamil Sathiyavedam is taken from The Free Bible Foundation's repository at a
    pinned commit, file by file, with its README (which says the printing is in the public domain in India) and its MIT
    LICENSE read again and kept beside the books. The Bíblia Bereia is taken from its makers' own download page, whose dedication is read again, as is
    the LEIA-ME.txt inside the archive.

    Every file installed, and every archive downloaded, is held to the hash read on 2026-12-01 in
    scripts/fetch-open-texts.sha256. The Bíblia Bereia is still being revised and its makers replace the archive at
    the same address, so a newer archive stops the run: read what changed before pinning it. -From installs an
    archive downloaded by hand (or kept from an earlier fetch) after checking it against the same pin.

    A folder already holding every pinned file with its hash is current and left alone. A folder that differs stops the
    run, naming the files, and nothing is replaced; move it aside to fetch again. A new folder is assembled in staging
    and moved into place only when whole. The Bereia's books, which the archive keeps under AT/ and NT/, are installed
    side by side under their own file names.

.EXAMPLE
    ./scripts/fetch-open-texts.ps1

.EXAMPLE
    ./scripts/fetch-open-texts.ps1 -Only BibliaBereia -From C:\Downloads\biblia-bereia-usfm.zip

.EXAMPLE
    ./scripts/fetch-open-texts.ps1 -Only BiblicaTagalog2025 -From C:\Downloads\797c5bee4849d8b3-rev2.zip
#>

[CmdletBinding()]
param(
    # The default matches Dataset:ResourcesPath: this project's own Resources folder.
    [string] $ResourcesPath = (Join-Path $PSScriptRoot '..' 'Resources'),

    # One folder name, where only one text is wanted. All of them by default.
    [string] $Only,

    # An archive already on disk, installed instead of downloading it; needs -Only.
    [string] $From
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

$Catalogue = 'https://ebible.org/Scriptures/translations.csv'
$BiblicaTerms = 'Creative Commons Attribution Share-Alike license 4.0'

$Texts = @(
    [pscustomobject]@{
        Folder = 'BibliaBereia'; Kind = 'site'; Books = 66; Verses = 31103
        Archive = 'https://www.bibliabereia.org/baixar/biblia-bereia-usfm.zip'
        Page = 'https://www.bibliabereia.org/baixar'
        Phrases = @('dedicada ao domínio público sob a Creative Commons CC0 1.0 Universal')
        Readme = 'LEIA-ME.txt'; ReadmePhrases = @('CC0 1.0 Universal')
    }
    [pscustomobject]@{
        Folder = 'BiblicaPortuguese2007'; Kind = 'ebible'; Id = 'poronbv'; Books = 66; Verses = 31105
        Phrases = @($BiblicaTerms, 'Biblica® Open Nova Bíblia Viva')
        Row = 'Copyright © 2007, 2010 Biblica, Inc.'
        Holder = 'https://open.bible/bibles/biblica-open-nova-b%C3%ADblia-viva-2007'
        HolderPhrases = @('Copyright © 2007, 2010 by Biblica, Inc.')
    }
    [pscustomobject]@{
        Folder = 'BiblicaCzech2012'; Kind = 'ebible'; Id = 'ceslb'; Books = 27; Verses = 7301
        Phrases = @($BiblicaTerms, 'Biblica® Open Slovo na cestu')
        Row = 'Copyright © 1988, 2000, 2012 Biblica, Inc.'
        Holder = 'https://open.bible/bibles/biblica-open-slovo-na-cestu-czech-living-new-testament'
        HolderPhrases = @('Copyright © 1988, 2000, 2012 by Biblica, Inc.')
    }
    [pscustomobject]@{
        Folder = 'BiblicaSwahili2015'; Kind = 'ebible'; Id = 'swhonen'; Books = 66; Verses = 31103
        Phrases = @($BiblicaTerms, 'Biblica® Toleo Wazi Neno')
        Row = 'Copyright © 1984, 1989, 2009, 2015 Biblica, Inc.'
        Holder = 'https://open.bible/bibles/biblica-open-kiswahili-contemporary-version-neno-2015'
        HolderPhrases = @('Copyright © 1984, 1989, 2009, 2015 by Biblica, Inc.')
    }
    [pscustomobject]@{
        Folder = 'BiblicaTagalog2025'; Kind = 'hand'; Books = 66; Verses = 30868
        Archive = 'https://open.bible/bibles/biblica-open-tagalog-contemporary-bible-2025#797c5bee4849d8b3-rev2.zip'
        Download = 'the "PARATEXT (USFM)" archive of revision 2 (Updated October 28, 2025)'
        Holder = 'https://open.bible/bibles/biblica-open-tagalog-contemporary-bible-2025'
        HolderPhrases = @('Copyright © 2009, 2011, 2014, 2015 Biblica, Inc.')
        Notice = '\rem Copyright © 2009, 2011, 2014, 2025 by Biblica, Inc.'
    }
    [pscustomobject]@{
        Folder = 'BiblicaPolish2016'; Kind = 'ebible'; Id = 'polsz'; Books = 27; Verses = 7915
        Phrases = @('Creative Commons Attribution-ShareAlike 4.0', 'Biblica® Słowo Życia, otwarty dostęp')
        Row = 'Copyright © 1991, 2005, 2016 Biblica, Inc.'
        Holder = 'https://open.bible/bibles/biblica-open-polish-living-new-testament-2016'
        HolderPhrases = @('Copyright © 1991, 2005, 2016 by Biblica, Inc.')
    }
    [pscustomobject]@{
        Folder = 'ElberfelderBibelkommentare2019'; Kind = 'ebible'; Id = 'deuelbbk'; Books = 66; Verses = 31165
        Phrases = @('Creative Commons Attribution-Noncommercial-No Derivatives license 4.0', 'Verbreitung des christlichen Glaubens e.V.')
        Row = 'Copyright © 2019 Verbreitung des christlichen Glaubens e.V.'
        Holder = 'https://open.bible/bibles/elberfelder-%C3%BCbersetzung-version-von-bibelkommentarede'
        HolderTerms = @('"licenseType":"CC_BY_NC_ND"', 'creativecommons.org/licenses/by-nc-nd/4.0')
        HolderPhrases = @('© 2019 by Verbreitung des christlichen Glaubens e.V.')
        HolderSite = 'https://www.bibelkommentare.de/bibel/elb_bk/vorwort'
        HolderSitePhrases = @('Lizensierung der ELB-BK', 'Keine Bearbeitungen', 'creativecommons.org/licenses/by-nc-nd/4.0')
    }
    [pscustomobject]@{
        Folder = 'Textbibel1906'; Kind = 'ebible'; Id = 'deutkw'; Books = 66; Verses = 31157
        Phrases = @('Public Domain', 'Textbibel von Kautzsch und Weizsäcker')
        Row = 'public domain'
    }
    [pscustomobject]@{
        Folder = 'TamilOldVersion1957'; Kind = 'github'; Books = 66; Verses = 31102
        Repository = 'tfbf/Bible-Tamil-Sathiyavedam-1957'; Commit = '23abdb4445e54ddc857d5651931292a70baed72a'
        Readme = 'README.md'
        ReadmePhrases = @('published by Bible Society of India and Ceylon in the year 1957', 'This Bible is in Public Domain in India')
        Licence = 'LICENSE'; LicencePhrases = @('MIT License', 'Copyright (c) 2019 The Free Bible Foundation')
    }
)

$Folders = ($Texts | ForEach-Object Folder) -join ', '
if ($Only) {
    $Texts = @($Texts | Where-Object { $_.Folder -eq $Only })
    if ($Texts.Count -eq 0) { throw "There is no text called `"$Only`" here. It is one of: $Folders." }
}
if ($From -and -not $Only) { throw '-From installs one archive, so it needs -Only naming the text it holds.' }

# The pins: <hash>  <folder>/<path> for every file installed, <hash>  archive:<url> for every download.
$Pins = @{}
$Archives = @{}
foreach ($line in Get-Content -Encoding UTF8 (Join-Path $PSScriptRoot 'fetch-open-texts.sha256')) {
    if ($line -match '^([0-9a-f]{64})\s+archive:(\S+)$') { $Archives[$Matches[2]] = $Matches[1] }
    elseif ($line -match '^([0-9a-f]{64})\s+(\S+)$') { $Pins[$Matches[2]] = $Matches[1] }
}

function Get-Hash([string] $Path) { (Get-FileHash -Algorithm SHA256 -LiteralPath $Path).Hash.ToLowerInvariant() }

function Get-Archive([string] $Uri, [string] $Path) {
    if ($From) {
        Copy-Item -LiteralPath $From -Destination $Path
        $found = Get-Hash $Path
        if ($found -ne $Archives[$Uri]) {
            throw "$From hashes to $found, not the $($Archives[$Uri]) pinned for $Uri; nothing was installed."
        }
        return
    }

    # eBible drops long connections; curl resumes, and the hash is the only check that knows the file is whole.
    for ($attempt = 1; $attempt -le 6; $attempt++) {
        curl.exe --silent --show-error --location --max-time 300 --continue-at - --user-agent 'essenthos' --output $Path $Uri
        if ((Test-Path $Path) -and (Get-Hash $Path) -eq $Archives[$Uri]) { return }
    }

    $found = if (Test-Path $Path) { Get-Hash $Path } else { 'nothing' }
    throw "$Uri hashes to $found, not the $($Archives[$Uri]) read on 2026-12-01. The publisher has changed it, so nothing " +
          'was installed; read what changed, and the terms, before pinning the new bytes.'
}

function Get-Page([string] $Uri) {
    $html = (Invoke-WebRequest -Uri $Uri -UseBasicParsing -Headers @{ 'User-Agent' = 'essenthos' }).Content
    [Net.WebUtility]::HtmlDecode(($html -replace '<[^>]+>', ' '))
}

function Assert-Says([string] $Content, [string[]] $Phrases, [string] $Where, [string] $Folder) {
    $flat = $Content -replace '[\s\u202a\u202c]+', ' '
    foreach ($phrase in $Phrases) {
        if (-not $flat.Contains($phrase, [StringComparison]::OrdinalIgnoreCase)) {
            throw "$Where no longer says `"$phrase`". The decision to take this text rests on that statement, so nothing " +
                  "was installed. Read what it says now and record it in Resources/$Folder/LICENCE.md before fetching again."
        }
    }
}

$resources = Resolve-Path $ResourcesPath
$staging = Join-Path ([IO.Path]::GetTempPath()) "open-texts-$([guid]::NewGuid().ToString('n'))"
New-Item -ItemType Directory -Force -Path $staging | Out-Null

try {
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $listing = $null

    foreach ($text in $Texts) {
        $root = Join-Path $resources $text.Folder
        $pinned = @($Pins.Keys | Where-Object { $_.StartsWith("$($text.Folder)/") } | Sort-Object)
        if ($pinned.Count -eq 0) { throw "fetch-open-texts.sha256 pins no file of $($text.Folder)." }

        # The folder may hold only the LICENCE.md git keeps; that is a folder never fetched, not a partial fetch.
        $present = @($pinned | Where-Object { Test-Path -LiteralPath (Join-Path $resources $_) })
        if ($present.Count -gt 0) {
            $differ = @($pinned | Where-Object {
                $path = Join-Path $resources $_
                -not (Test-Path -LiteralPath $path) -or (Get-Hash $path) -ne $Pins[$_]
            })
            if ($differ.Count -eq 0) {
                Write-Host "$($text.Folder) is current ($($pinned.Count) files as pinned)."
                continue
            }

            throw "In $root these are missing or differ from the pinned bytes: $($differ -join ', '). Nothing was replaced; " +
                  'move the folder aside to fetch again.'
        }

        if ($text.Kind -eq 'hand' -and -not $From) {
            throw "$($text.Folder) is not fetched by this script: its rights holder's site refuses programs and no other " +
                  "copy is pinned. Download $($text.Download) from $($text.Holder) in a browser, then run " +
                  "-Only $($text.Folder) -From <the zip>; its SHA-256 must be the one pinned in fetch-open-texts.sha256."
        }

        $work = Join-Path $staging $text.Folder
        $built = Join-Path $staging "$($text.Folder).built"
        New-Item -ItemType Directory -Force -Path $work, $built | Out-Null
        $zip = Join-Path $work 'archive.zip'
        $unpacked = Join-Path $work 'x'

        if ($text.Holder) {
            Write-Host "$($text.Folder): reading the rights holder's page $($text.Holder)"
            try {
                $html = (Invoke-WebRequest -Uri $text.Holder -UseBasicParsing -Headers @{ 'User-Agent' = 'essenthos' }).Content
            }
            catch {
                $html = $null
                Write-Warning ("$($text.Holder) did not answer this program ($($_.Exception.Message)); the holder's terms " +
                               "rest on the reading quoted in Resources/$($text.Folder)/LICENCE.md.")
            }
            if ($html) {
                $terms = if ($text.HolderTerms) { $text.HolderTerms } else { @('"licenseType":"CC_BY_SA"', 'creativecommons.org/licenses/by-sa/4.0') }
                Assert-Says ($html -replace '\\"', '"') (@($terms) + $text.HolderPhrases) $text.Holder $text.Folder
            }
        }

        if ($text.HolderSite) {
            Write-Host "$($text.Folder): reading the rights holder's own site $($text.HolderSite)"
            Assert-Says (Get-Page $text.HolderSite) $text.HolderSitePhrases $text.HolderSite $text.Folder
        }

        if ($text.Kind -eq 'ebible') {
            $page = "https://ebible.org/$($text.Id)/copyright.htm"
            Write-Host "$($text.Folder): reading $page"
            Assert-Says (Get-Page $page) $text.Phrases $page $text.Folder

            if (-not $listing) {
                $listing = Join-Path $staging 'translations.csv'
                Invoke-WebRequest -Uri $Catalogue -OutFile $listing -Headers @{ 'User-Agent' = 'essenthos' }
            }
            $row = Import-Csv $listing -Encoding UTF8 | Where-Object { $_.translationId -eq $text.Id }
            if (-not $row -or $row.Copyright -ne $text.Row -or $row.Redistributable -ne 'True') {
                throw "eBible's catalogue says Copyright=`"$($row.Copyright)`", Redistributable=`"$($row.Redistributable)`" " +
                      "for $($text.Id), where it said `"$($text.Row)`" and `"True`"; nothing was installed."
            }

            $uri = "https://ebible.org/Scriptures/$($text.Id)_usfm.zip"
            Get-Archive $uri $zip
            [IO.Compression.ZipFile]::ExtractToDirectory($zip, $unpacked)

            $copy = Join-Path $unpacked 'copr.htm'
            if (-not (Test-Path $copy)) { throw "The archive carries no copr.htm, so the terms would not travel with the bytes." }
            Assert-Says ([Net.WebUtility]::HtmlDecode(([IO.File]::ReadAllText($copy) -replace '<[^>]+>', ' '))) `
                $text.Phrases "the copr.htm inside $uri" $text.Folder
            $books = @(Get-ChildItem $unpacked -Filter '*.usfm')
            $keep = @($copy)
        }
        elseif ($text.Kind -eq 'github') {
            # A commit's files never change, so each is fetched at it and held to its own pin; the books sit under usfm/.
            $base = "https://raw.githubusercontent.com/$($text.Repository)/$($text.Commit)"
            New-Item -ItemType Directory -Force -Path $unpacked | Out-Null
            Write-Host "$($text.Folder): fetching $($pinned.Count) files of $($text.Repository) at $($text.Commit)"
            foreach ($file in $pinned) {
                $name = $file.Substring($text.Folder.Length + 1)
                $remote = if ($name.EndsWith('.usfm', [StringComparison]::OrdinalIgnoreCase)) { "usfm/$name" } else { $name }
                curl.exe --silent --show-error --location --fail --max-time 120 --retry 3 --user-agent 'essenthos' `
                    --output (Join-Path $unpacked $name) "$base/$remote"
                if ($LASTEXITCODE -ne 0) { throw "$base/$remote could not be fetched; nothing was installed." }
            }

            $readme = Join-Path $unpacked $text.Readme
            $licence = Join-Path $unpacked $text.Licence
            Assert-Says ([IO.File]::ReadAllText($readme)) $text.ReadmePhrases "the $($text.Readme) at $($text.Commit)" $text.Folder
            Assert-Says ([IO.File]::ReadAllText($licence)) $text.LicencePhrases "the $($text.Licence) at $($text.Commit)" $text.Folder
            $books = @(Get-ChildItem $unpacked -Filter '*.usfm')
            $keep = @($readme, $licence)
        }
        elseif ($text.Kind -eq 'hand') {
            Get-Archive $text.Archive $zip
            [IO.Compression.ZipFile]::ExtractToDirectory($zip, $unpacked)

            # The archive carries no page of terms; every book states the holder's copyright, and that line travels.
            $books = @(Get-ChildItem $unpacked -Filter '*.usfm' -Recurse)
            $unmarked = @($books | Where-Object { -not ((Get-Content -Encoding UTF8 -TotalCount 5 $_.FullName) -join "`n").Contains($text.Notice) })
            if ($unmarked.Count -gt 0) {
                throw "These books do not state `"$($text.Notice)`": $($unmarked.Name -join ', '); nothing was installed."
            }
            $keep = @()
        }
        else {
            Write-Host "$($text.Folder): reading $($text.Page)"
            Assert-Says (Get-Page $text.Page) $text.Phrases $text.Page $text.Folder

            $uri = $text.Archive
            Get-Archive $uri $zip
            [IO.Compression.ZipFile]::ExtractToDirectory($zip, $unpacked)

            $readme = Join-Path $unpacked $text.Readme
            if (-not (Test-Path $readme)) { throw "The archive carries no $($text.Readme), so the terms would not travel with the bytes." }
            Assert-Says ([IO.File]::ReadAllText($readme)) $text.ReadmePhrases "the $($text.Readme) inside $uri" $text.Folder
            $books = @(Get-ChildItem $unpacked -Filter '*.usfm' -Recurse)
            $keep = @($readme)
        }

        $verses = ($books | ForEach-Object { Get-Content -Encoding UTF8 $_.FullName } |
            ForEach-Object { [regex]::Matches($_, '\\v \d').Count } | Measure-Object -Sum).Sum
        if ($books.Count -ne $text.Books -or $verses -ne $text.Verses) {
            throw "The archive holds $($books.Count) books and $verses verses, where the edition has $($text.Books) and " +
                  "$($text.Verses); nothing was installed."
        }

        $books | Copy-Item -Destination $built
        $keep | Copy-Item -Destination $built

        $differ = @($pinned | Where-Object {
            $path = Join-Path $built $_.Substring($text.Folder.Length + 1)
            -not (Test-Path -LiteralPath $path) -or (Get-Hash $path) -ne $Pins[$_]
        })
        $extra = @(Get-ChildItem $built -File | Where-Object { "$($text.Folder)/$($_.Name)" -notin $pinned })
        if ($differ.Count -gt 0 -or $extra.Count -gt 0) {
            throw "These differ from the pinned bytes although the archive matched: $(@($differ) + @($extra.Name) -join ', '). " +
                  'Nothing was installed.'
        }

        if (Test-Path $root) { Get-ChildItem -LiteralPath $built | Move-Item -Destination $root }
        else { Move-Item -LiteralPath $built -Destination $root }
        $size = (Get-ChildItem $root -Recurse -File | Measure-Object -Property Length -Sum).Sum / 1MB
        Write-Host ("  {0} files, {1:N1} MB in {2}" -f $pinned.Count, $size, $root)
    }

    Write-Host "Then run: python scripts/corpus-manifest.py --folders $(($Texts | ForEach-Object Folder) -join ',')"
}
finally {
    Remove-Item -Recurse -Force -Path $staging -ErrorAction SilentlyContinue
}
