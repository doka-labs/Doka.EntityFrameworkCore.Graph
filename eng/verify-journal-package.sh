#!/usr/bin/env bash
set -euo pipefail

feed="$(cd "${1:?Supply the local package directory}" && pwd)"
version="${2:?Supply the Graph package version}"
work="$(mktemp -d)"
trap 'rm -rf -- "$work"' EXIT

# WHY: Exercise the actual NuGet imports outside the repository, without a cached Graph development build.
cp global.json Directory.Packages.props "$work/"
cp tests/integrations/PackageConsumer/Consumer.csproj.in "$work/Consumer.csproj"
cp tests/integrations/PackageConsumer/Program.cs "$work/"
cd "$work"
export NUGET_PACKAGES="$work/packages"
cat > NuGet.config <<'XML'
<configuration>
  <packageSources>
    <clear />
    <add key="local" value="%GRAPH_FEED%" />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
  <packageSourceMapping>
    <packageSource key="local">
      <package pattern="Doka.Graph" />
      <package pattern="Doka.EntityFrameworkCore.Graph*" />
    </packageSource>
    <packageSource key="nuget.org"><package pattern="*" /></packageSource>
  </packageSourceMapping>
</configuration>
XML
export GRAPH_FEED="$feed"

for guarded in false true; do
  dotnet publish -c Release -o "$work/$guarded" -p:GraphVersion="$version" -p:Guarded="$guarded"
  dotnet "$guarded/Consumer.dll"
done

if grep -qi SafeMigrations false/Consumer.deps.json || compgen -G 'false/*SafeMigrations*.dll'; then
  echo 'The plain consumer acquired a SafeMigrations dependency.' >&2
  exit 1
fi

# WHY: Reproduce a stale CopyLocal output without modifying a hard link to the package cache.
adapter=Doka.EntityFrameworkCore.Graph.MySql.SafeMigrations.dll
output="bin/Release/net10.0/$adapter"
cp "$output" stale
printf 'X' | dd of=stale bs=1 count=1 conv=notrunc 2>/dev/null
touch -r "$output" stale
mv stale "$output"
dotnet build -c Release --no-restore -p:GraphVersion="$version" -p:Guarded=true
cmp "true/$adapter" "$output"
