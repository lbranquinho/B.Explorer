# PostToolUse: depois de editar um .cs, so compila (build.cmd check). Erro volta para o Claude corrigir (exit 2).
$in = [Console]::In.ReadToEnd() | ConvertFrom-Json
$f = $in.tool_input.file_path
if (-not $f -or $f -notmatch '\.cs$') { exit 0 }
Set-Location $in.cwd
# .\ explicito: o Claude Code roda com NoDefaultCurrentDirectoryInExePath=1, e ai o cmd nao acha build.cmd na pasta atual
$out = cmd /c .\build.cmd check 2>&1
if ($LASTEXITCODE -ne 0) {
  $err = $out | Select-String 'error' | Select-Object -First 15 | Out-String
  [Console]::Error.WriteLine("A compilacao falhou depois de editar $f`n$err")
  exit 2
}
exit 0
