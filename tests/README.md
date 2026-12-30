# Offline image selection tests

Run from the repository root with the SDK pinned in `global.json` and both .NET 8 and 10
runtimes. The first run restores NuGet packages. The tests use synthetic credentials and no live services. HTTP responses are simulated.
Use only fictitious fixtures and simulated API responses for development and tests.
Never collect real TMDB content for AI training, AI validation or datasets.

```bash
# Isolated Jellyfin 12.4 compatibility build and tests (Bash)
dotnet test tests/LanguageAwareImages.Tests.csproj -c Release -p:RestoreLockedMode=true -f net10.0 \
  -p:Jellyfin12Version=12.4.0 --artifacts-path "$(mktemp -d)" \
  -- RunConfiguration.TreatNoTestsAsError=true

# Release baselines (net8.0 / 10.10.7 and net10.0 / 12.0.0)
dotnet test tests/LanguageAwareImages.Tests.csproj -c Release -p:RestoreLockedMode=true \
  -- RunConfiguration.TreatNoTestsAsError=true
```

- `ProviderTests` checks language matching and the provider's ranking and mapping.
  `LocalMovieProvider` supplies per-test settings, an item-level metadata language
  and in-memory image lists through the provider's existing fetch delegate.
- `JellyfinSortingTests` checks Jellyfin's own `OrderByLanguageDescending`
  directly and with the plugin's labels and scores. Jellyfin 12 rounds to one
  decimal. The worst-case fallback score of 2.94 must stay below 3.
- `NetworkTests` and `ConfigurationTests` cover retry limits, cancellation,
  privacy, image destinations, language and size validation, and UI defaults.
- `CredentialTests` checks missing keys, rotation during requests, episode cache
  isolation, partial seasons, User-Agent and authentication failures with local HTTP fixtures.
- `EpisodeTitleCacheTests` checks fixed expiry, idle cleanup, capacity and concurrent access.
- `ActivityTests` simulates the authentication endpoint, overlapping tests, timeouts, rate limits and credential changes. `AdminTests` uses real ASP.NET Core MVC on a temporary loopback port with fixture authentication, Jellyfin’s administrator claim rule and in-memory XML. No external API is called.
- Run `node tests/preview.mjs` from the root. This uses built-in Node modules. The same eight cases in priorities.json run against the embedded page and the C# provider in `PriorityTests`. `CatalogTests` uses real Jellyfin DTOs and models version selection.
- Check the test count for each target (currently 100). These checks do not
  load the plugin into a server or exercise live TMDB, library refresh,
  provider precedence, or installation on ARM64.

For another .NET 10 Jellyfin release, repeat the compatibility command with
its NuGet version and a fresh output directory. To keep it in CI, repeat the
compatibility step with a distinct artifacts path before baseline tests.
`JellyfinVersions.props` supplies shared defaults. Never pass the compatibility
override to release packaging.

## SDK and NuGet locks

CI installs SDK 8.0.428 for the .NET 8 runtime and reads the build SDK from
`global.json`. Both projects use `packages.lock.json` for baseline builds and
`packages.jellyfin-12.4.0.lock.json` for the separate compatibility build.

For explicit restores use `dotnet restore tests/LanguageAwareImages.Tests.csproj --locked-mode`.
For compatibility add `-p:Jellyfin12Version=12.4.0 --artifacts-path "$compat"`
with a fresh directory, and reuse those options with `dotnet test --no-restore`.
Only during a deliberate dependency or target update replace `--locked-mode`
with `--use-lock-file --force-evaluate`, review the lockfiles and run both
locked restores again.
