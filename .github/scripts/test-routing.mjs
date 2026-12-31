export function route(files, { manual = false, expected = files.length } = {}) {
  const all = manual || files.length !== expected || !files.length;
  const gates = { github: all, agents: all, coderabbit: all, frontend: all, backend: all };
  for (const { filename, previous_filename, status } of files) {
    if (previous_filename || status === 'removed') gates.agents = true;
    for (const path of [filename, previous_filename].filter(Boolean)) {
      if (path === '.coderabbit.yml') gates.coderabbit = true;
      if (/^(AGENTS\.md$|\.(agents|skillshare)\/|\.github\/scripts\/pr-monitor|src\/AppHost\/ClientApp\/package\.json$)/.test(path)) gates.agents = true;
      if (/^\.github\/(workflows|actions)\//.test(path)) gates.github = gates.agents = true;
      if (path.startsWith('src/AppHost/ClientApp/') || path.startsWith('.github/actions/client-app-install/')) {
        gates.frontend = true;
      } else if (/^(src|tests|tools)\/|^docker\/Dockerfile$|^\.github\/(actions\/dotnet-setup\/|scripts\/test-matrix)/.test(path)) {
        gates.backend = true;
        if (/^src\/.*(?:(?:DTO|Endpoint|Request|Response)\.cs$|\.Contracts\/)/.test(path)) gates.frontend = true;
      } else if (/^\.github\/(?:workflows\/|actions\/|scripts\/(?:test-|ci-))|(?:^|\/)(?:.*\.(?:slnx?|csproj|props|targets|ruleset|globalconfig|DotSettings)|Directory\..*|global\.json|packages\.lock\.json|[Nn]u[Gg]et\.[Cc]onfig|\.editorconfig|dotnet-tools\.json)$/.test(path)) {
        gates.backend = gates.frontend = true;
      }
    }
  }
  return gates;
}
