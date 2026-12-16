#!/bin/zsh
# 发布新版本 (在 Mac 上交叉编译): 单元测试、翻译检查、发布单文件 Spacious.exe (x64)、
# 打 tag、发布 GitHub Release, 然后更新官网 /apps/spacious 页的下载数据。
#
#   ./scripts/release.sh 1.1.8                 # 发布
#   ./scripts/release.sh 1.1.8 --notes "…"     # 自定义发布说明
#   ./scripts/release.sh 1.1.8 --no-site       # 不更新官网
#
# 官网的数据在 Luymnfield/toolula-import-hub-0675dfeb 的
# src/content/desktop-apps-releases.json, 由那里的 scripts/desktop-apps-release.ts
# 从各 App 最新的 GitHub Release 生成; 官网的 desktop-apps-release.yml 每天也会同步一次。
# 和 Toolula PDF 的 scripts/release-mac.sh 同一个做法。上传到 Hostinger 后生效。
# 注意: Mac 上只跑与系统无关的测试 ([WindowsFact] 会跳过), 冒烟测试要在 Windows 上跑。
set -e
cd "$(dirname "$0")/.."

REPO="Luymnfield/spacious-windows"
SITE_REPO="${TOOLULA_SITE_REPO:-Luymnfield/toolula-import-hub-0675dfeb}"
DOTNET="$(command -v dotnet || echo "$HOME/.dotnet/dotnet")"

VERSION="" NOTES="" SITE=1
while [[ $# -gt 0 ]]; do
  case "$1" in
    --notes) NOTES="$2"; shift 2 ;;
    --no-site) SITE=0; shift ;;
    -*) echo "未知参数: $1"; exit 1 ;;
    *) VERSION="$1"; shift ;;
  esac
done
[[ "$VERSION" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]] || { echo "用法: ./scripts/release.sh <版本号, 例如 1.1.8> [--notes …] [--no-site]"; exit 1; }
[[ -x "$DOTNET" ]] || { echo "没找到 .NET SDK (dotnet)"; exit 1; }
gh release view "v$VERSION" -R "$REPO" >/dev/null 2>&1 && { echo "v$VERSION 已经发布过了"; exit 1; }
[[ -z "$(git status --porcelain -- src tests Localization tools scripts)" ]] || { echo "代码有未提交的改动, 先提交"; exit 1; }

# 更新官网 /apps/spacious 的下载数据: 只稀疏克隆官网的 scripts/ 和 src/content/ (几百 KB)。
site_refresh() {
  local tmp
  tmp=$(mktemp -d) || return 1
  (
    gh repo clone "$SITE_REPO" "$tmp/site" -- -q --depth 1 --branch main --filter=blob:none --sparse &&
      cd "$tmp/site" &&
      git sparse-checkout set scripts src/content &&
      GH_TOKEN=$(gh auth token) bun scripts/desktop-apps-release.ts > /dev/null &&
      if git diff --quiet -- src/content/desktop-apps-releases.json; then
        echo "✓ 官网下载数据已经是最新"
      else
        git add src/content/desktop-apps-releases.json &&
          git commit -qm "apps: Spacious for Windows $VERSION release data" &&
          git push -q origin HEAD:main &&
          echo "✓ 官网下载数据已提交到 $SITE_REPO main (下次上传 Hostinger 后生效)"
      fi
  )
  local rc=$?
  rm -rf "$tmp"
  return $rc
}

perl -pi -e "s#<Version>[^<]*</Version>#<Version>$VERSION</Version>#" Directory.Build.props

"$DOTNET" test tests/Tidy.Core.Tests -c Release
python3 Localization/extract.py --check

rm -rf artifacts
"$DOTNET" publish src/Tidy.App -c Release -r win-x64 --self-contained true \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true \
  -o artifacts
EXE=artifacts/Spacious.exe
[[ -f "$EXE" ]] || { echo "没有生成 $EXE"; exit 1; }

git add Directory.Build.props
git diff --cached --quiet || git commit -qm "Version $VERSION"
git push -q origin HEAD
git tag -f "v$VERSION" >/dev/null
git push -q origin "v$VERSION"

[[ -n "$NOTES" ]] || NOTES="Spacious $VERSION for Windows 10 and 11 (x64; runs on Windows 11 ARM laptops through Windows' x64 emulation).

Download Spacious.exe and double-click it; there is nothing to install. The file is not yet code-signed: if SmartScreen warns, click “More info”, then “Run anyway”."
# 自动更新 (1.7 起): update.json 写着版本、下载地址、大小和 SHA-256, 用钥匙串里的私钥签名 (update.json.sig).
# 程序用内置的公钥验证签名, 再核对下载的 exe, 都对上了才替换. 私钥永远不进仓库.
UPDATE_KEY=$(security find-generic-password -s "Spacious Windows update signing key" -a ecdsa-p256 -w 2>/dev/null) \
  || { echo "钥匙串里没有更新签名私钥 (Spacious Windows update signing key)"; exit 1; }
SIZE=$(stat -f%z "$EXE")
SHA=$(shasum -a 256 "$EXE" | cut -d' ' -f1)
VERSION="$VERSION" SIZE="$SIZE" SHA="$SHA" NOTES="$NOTES" REPO="$REPO" python3 -c '
import json, os
e = os.environ
url = "https://github.com/" + e["REPO"] + "/releases/download/v" + e["VERSION"] + "/Spacious.exe"
print(json.dumps({"version": e["VERSION"], "url": url, "size": int(e["SIZE"]), "sha256": e["SHA"], "notes": e["NOTES"]}, ensure_ascii=False, indent=1))
' > artifacts/update.json
"$DOTNET" build tools/UpdateKey -c Release -v q -o artifacts/updatekey >/dev/null
SPACIOUS_WIN_UPDATE_KEY="$UPDATE_KEY" "$DOTNET" artifacts/updatekey/UpdateKey.dll sign artifacts/update.json
unset UPDATE_KEY

gh release create "v$VERSION" "$EXE" artifacts/update.json artifacts/update.json.sig -R "$REPO" --title "Spacious $VERSION for Windows" --notes "$NOTES"
echo "✓ 已发布: https://github.com/$REPO/releases/tag/v$VERSION"

if [[ $SITE == 1 ]]; then
  site_refresh || echo "! 官网下载数据没有更新; 在官网仓库里运行: bun scripts/desktop-apps-release.ts"
fi
