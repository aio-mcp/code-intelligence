#!/usr/bin/env bash
set -euo pipefail

mode="source"
version=""
aio_args=()

while [ $# -gt 0 ]; do
  case "$1" in
    --nuget)
      mode="nuget"
      if [ $# -gt 1 ] && [ "${2#-}" = "$2" ]; then
        version="$2"
        shift
      fi
      ;;
    --source)
      mode="source"
      ;;
    --home)
      if [ $# -lt 2 ]; then
        echo "--home requires a directory" >&2
        exit 1
      fi
      aio_args+=("$1" "$2")
      shift
      ;;
    *)
      aio_args+=("$1")
      ;;
  esac
  shift
done

if ! command -v aio-mcp >/dev/null 2>&1; then
  echo "aio-mcp was not found. Install the AIO MCP CLI first:" >&2
  echo "  dotnet tool install --global AIO.Core" >&2
  exit 1
fi

install_payload() {
  local payload="$1"
  if [ ${#aio_args[@]} -gt 0 ]; then
    aio-mcp install "$payload" --grant --trust "${aio_args[@]}"
  else
    aio-mcp install "$payload" --grant --trust
  fi
}

if [ "$mode" = "nuget" ]; then
  if ! command -v curl >/dev/null 2>&1 || ! command -v unzip >/dev/null 2>&1; then
    echo "Installing from NuGet requires curl and unzip." >&2
    exit 1
  fi

  package_id="AioMcp.Plugins.CodeIntelligence"
  package_lower="aiomcp.plugins.codeintelligence"
  if [ -z "$version" ]; then
    version="$(curl -fsSL "https://api.nuget.org/v3-flatcontainer/${package_lower}/index.json" \
      | tr -d '\n' \
      | grep -o '"[0-9][^"]*"' \
      | tr -d '"' \
      | tail -n 1)"
  fi

  if [ -z "$version" ]; then
    echo "Could not determine the latest ${package_id} version from NuGet." >&2
    exit 1
  fi

  package_url="https://api.nuget.org/v3-flatcontainer/${package_lower}/${version}/${package_lower}.${version}.nupkg"
  tmp_dir="$(mktemp -d)"
  trap 'rm -rf "${tmp_dir:-}"' EXIT

  echo "Downloading ${package_id} ${version} from NuGet..."
  curl -fsSL "$package_url" -o "$tmp_dir/plugin.nupkg"
  unzip -q "$tmp_dir/plugin.nupkg" -d "$tmp_dir/extracted"

  payload="$tmp_dir/extracted/lib/net10.0"
  if [ ! -f "$payload/aio.plugin.json" ] || [ ! -f "$payload/AioMcp.Plugins.CodeIntelligence.dll" ]; then
    echo "The NuGet package ${package_id} ${version} does not contain an installable plugin payload." >&2
    echo "Install from source with ./scripts/install.sh instead, or use a release that includes the plugin manifest next to the assembly." >&2
    exit 1
  fi

  install_payload "$payload"
  exit 0
fi

if [ -z "${BASH_SOURCE[0]:-}" ] || [ ! -f "${BASH_SOURCE[0]}" ]; then
  echo "Source install requires a clone of the repository. Run ./scripts/install.sh from the repo." >&2
  exit 1
fi

script_dir="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
repo_root="$(cd "$script_dir/.." && pwd)"
cd "$repo_root"

dotnet build modules/AioPlugin/Source/AioMcp.Plugins.CodeIntelligence.csproj --configuration Release --nologo
install_payload "$repo_root/modules/AioPlugin/Source/bin/Release/net10.0"
