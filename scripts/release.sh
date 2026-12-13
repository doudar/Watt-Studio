#!/usr/bin/env bash
set -euo pipefail

: "${VERSION:?Missing build version}" "${GITHUB_SHA:?Missing commit}"
[[ $VERSION =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]]
[[ $(git rev-parse HEAD) == "$GITHUB_SHA" ]]
tag="v$VERSION"
assets=()
for suffix in win-x64.msi linux-x64.deb osx-arm64.pkg osx-x64.pkg; do
    file="Watt-Studio-$VERSION-$suffix"
    [[ -s "installers/$file" ]] || { echo "Missing $file" >&2; exit 1; }
    assets+=("$file")
done
[[ -s installers/Watt-Studio.html ]] || { echo "Missing offline browser app" >&2; exit 1; }
assets+=("Watt-Studio.html")
(cd installers && sha256sum "${assets[@]}" > SHA256SUMS.txt)

# A retry may find a tag or a partially uploaded draft. Never move a tag or
# replace published assets, including when rerunning a historical build.
if git show-ref --verify --quiet "refs/tags/$tag"; then
    [[ $(git rev-list -n 1 "$tag") == "$GITHUB_SHA" ]] || { echo "$tag belongs to another commit" >&2; exit 1; }
else
    git tag "$tag" "$GITHUB_SHA"
    git push origin "refs/tags/$tag"
fi

if draft=$(gh release view "$tag" --json isDraft --jq '.isDraft'); then
    if [[ $draft == false ]]; then
        echo "$tag is already published."
        exit 0
    fi
else
    gh release create "$tag" --verify-tag --draft --generate-notes --title "Watt-Studio $VERSION"
fi
gh release upload "$tag" "${assets[@]/#/installers/}" installers/SHA256SUMS.txt --clobber
gh release edit "$tag" --draft=false
