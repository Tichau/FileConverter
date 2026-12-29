#!/usr/bin/env bash
# Print the version of the application (major.minor.patch), after checking that it has a change log.
set -euo pipefail

version=$(grep -oP '<Version>\K[0-9]+\.[0-9]+\.[0-9]+(?=</Version>)' Directory.Build.props)

# The changelog omits a patch number of 0.
if ! grep -qxF "## Version ${version%.0}" <(tr -d '\r' < CHANGELOG.md); then
    echo "CHANGELOG.md has no '## Version ${version%.0}' section." >&2
    exit 1
fi

echo "$version"
