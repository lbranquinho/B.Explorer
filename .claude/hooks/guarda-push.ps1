# PreToolUse: o repositorio no GitHub e publico. So a branch 'publico' sobe, e sem force/mirror/all/tags.
$in = [Console]::In.ReadToEnd() | ConvertFrom-Json
$c = [string]$in.tool_input.command
if ($c -match '\bgit\b.*\bpush\b') {
  if ($c -match '(--force|\s-f\b|--mirror|--all|--tags|\s\+)' -or $c -notmatch '\bpublico\b') {
    [Console]::Error.WriteLine("Bloqueado pelo hook: so a branch 'publico' sobe para o GitHub, sem --force, --mirror, --all ou --tags. Peca ao Leandro para fazer o push.")
    exit 2
  }
}
exit 0
