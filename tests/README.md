# Offline image selection tests

Run from the repository root with the SDK pinned in `global.json` and both .NET 8 and 10
runtimes. The first run restores NuGet packages. The tests use no TMDB
credentials or live services. HTTP responses are simulated.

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
- Check the test count for each target (currently 64). These checks do not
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
