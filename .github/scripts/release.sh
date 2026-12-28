#!/usr/bin/env bash
# Run in the publisher after downloading the desktop packages from this workflow.
set -euo pipefail

cd release
base="Karaokous-$TAG"
packages=(
  "$base-linux-x64.AppImage"
  "$base-linux-x64.deb"
  "$base-linux-x64.rpm"
  "$base-linux-x64.tar.gz"
  "$base-osx-arm64.dmg"
  "$base-osx-x64.dmg"
  "$base-win-x64.exe"
  "$base-osx-arm64.tar.gz"
  "$base-osx-x64.tar.gz"
  "$base-win-x64.zip"
)
for package in "${packages[@]}"; do
  if [[ ! -f "$package" || ! -s "$package" || -L "$package" ]]; then
    echo "Missing or invalid package: $package" >&2
    exit 1
  fi
  case "$package" in
    *.zip) unzip -tq "$package" ;;
    *.tar.gz) tar -tzf "$package" > /dev/null ;;
  esac
done
sha256sum "${packages[@]}" > SHA256SUMS

repo="repos/$GH_REPO"
verify_tag() {
  if [[ "$(gh api "$repo/commits/refs/tags/$TAG" --jq .sha)" != "$REVISION" ]]; then
    echo "Tag $TAG no longer points to $REVISION" >&2
    exit 1
  fi
}

verify_tag
tags=$(gh api --paginate "$repo/releases?per_page=100" --jq '.[].tag_name')
if grep -Fxq "$TAG" <<< "$tags"; then
  echo "A release or draft already exists for $TAG" >&2
  exit 1
fi

prerelease=false
if [[ "$TAG" == *-rc* ]]; then
  prerelease=true
fi

# Include direct commits as well as pull requests. Compare candidates and the
# final release to the previous stable tag so the final notes cover all RCs.
previous=$(git describe --tags --abbrev=0 --match '[0-9]*.[0-9]*.[0-9]*' \
  --exclude '*-*' --exclude "$TAG" "$REVISION" 2>/dev/null || true)
range=$REVISION
if [[ -n "$previous" ]]; then
  range="$previous..$REVISION"
fi

# Bound the initial release body even for repositories with a long history.
commits=$(git log -100 --format='- %h %<(240,trunc)%s' "$range" -- | sed 's/ *$//')
notes="## What's changed

${commits:-No new commits since the previous release.}"
if [[ -n "$previous" ]]; then
  notes+="

[Full changelog](https://github.com/$GH_REPO/compare/$previous...$TAG)"
fi

# Keep the release private until GitHub confirms the exact asset set and hashes.
id=$(gh api "$repo/releases" -f tag_name="$TAG" -f target_commitish="$REVISION" \
  -f name="Karaokous $TAG" -f body="$notes" -F draft=true -F prerelease="$prerelease" --jq .id)
gh release upload "$TAG" "${packages[@]}" SHA256SUMS

uploaded=$(gh api "$repo/releases/$id/assets" --jq '.[] | "\(.digest)  \(.name)"')
expected=$({ cat SHA256SUMS; sha256sum SHA256SUMS; } | sed 's/^/sha256:/')
diff -u <(sort <<< "$expected") <(sort <<< "$uploaded")
verify_tag

if [[ "$DRAFT" == false ]]; then
  gh api --method PATCH "$repo/releases/$id" -F draft=false --jq .html_url
fi
