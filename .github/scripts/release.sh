#!/usr/bin/env bash
# Run in the publisher after downloading the four archives from this workflow.
set -euo pipefail

cd release
base="Karaokous-$TAG"
archives=(
  "$base-linux-x64.tar.gz"
  "$base-osx-arm64.tar.gz"
  "$base-osx-x64.tar.gz"
  "$base-win-x64.zip"
)
for archive in "${archives[@]}"; do
  if [[ ! -f "$archive" || ! -s "$archive" || -L "$archive" ]]; then
    echo "Missing or invalid archive: $archive" >&2
    exit 1
  fi
  case "$archive" in
    *.zip) unzip -tq "$archive" ;;
    *.tar.gz) tar -tzf "$archive" > /dev/null ;;
  esac
done
sha256sum "${archives[@]}" > SHA256SUMS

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

# Keep the release private until GitHub confirms the exact asset set and hashes.
notes=$(cat "../.github/releases/$TAG.md")
id=$(gh api "$repo/releases" -f tag_name="$TAG" -f target_commitish="$REVISION" \
  -f name="Karaokous $TAG" -f body="$notes" -F draft=true -F prerelease="$prerelease" --jq .id)
gh release upload "$TAG" "${archives[@]}" SHA256SUMS

uploaded=$(gh api "$repo/releases/$id/assets" --jq '.[] | "\(.digest)  \(.name)"')
expected=$({ cat SHA256SUMS; sha256sum SHA256SUMS; } | sed 's/^/sha256:/')
diff -u <(sort <<< "$expected") <(sort <<< "$uploaded")
verify_tag

if [[ "$DRAFT" == false ]]; then
  gh api --method PATCH "$repo/releases/$id" -F draft=false --jq .html_url
fi
