param([ValidateSet('major','minor','patch')][string]$Bump = 'patch')
$ErrorActionPreference = 'Stop'
Set-Location "$PSScriptRoot\.."
function Run($program, [string[]]$arguments) {
    & $program @arguments
    if ($LASTEXITCODE) { throw "$program failed" }
}
if ((Run git @('branch','--show-current')) -ne 'main' -or (Run git @('status','--porcelain'))) {
    throw 'Start on clean, up-to-date main.'
}
$file = 'Directory.Build.props'
$text = Get-Content $file -Raw
$v = [version]([xml]$text).Project.PropertyGroup.Version
$next = switch ($Bump) {
    major { "$($v.Major+1).0.0" }
    minor { "$($v.Major).$($v.Minor+1).0" }
    patch { "$($v.Major).$($v.Minor).$($v.Build+1)" }
}
Run git @('switch','-c',"release/$next")
Set-Content $file ($text.Replace("<Version>$v</Version>", "<Version>$next</Version>")) -NoNewline -Encoding utf8
Run git @('commit','-m',"Release $next",'--',$file)
Run git @('push','-u','origin','HEAD')
Run gh @('pr','create','--base','main','--title',"Release $next",'--body','Version-only bump. Merge after CI to publish the Windows ZIP.')
