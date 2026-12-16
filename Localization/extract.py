#!/usr/bin/env python3
"""从源码里找出所有界面文字 (翻译表的键):
  C#:   L("中文")  Loc.T("中文")
  XAML: {local:T 中文}  {local:T '中文'}
用法: extract.py            -> 写 keys.json (带出现位置, 给翻译参考)
      extract.py --check    -> 和 translations.json 对比: 缺少的翻译 / 不再使用的键 / 占位符数量不对"""
import json, pathlib, re, sys

ROOT = pathlib.Path(__file__).resolve().parent.parent
LANGS = ["en", "zh-Hant", "ja", "ko", "de", "fr", "es", "pt", "ru"]
# 左侧栏的小字: 空间很小, 译文要短
SHORT = {"清理", "卸载", "启动项", "重复项", "空间", "内存", "扫描中", "未扫描", "很干净", "需要授权", "程序", "%@ 个",
         "%@ 个开启", "登录时", "压力%@", "正常", "偏高", "紧张", "剩 %@", "概览", "维护", "监控", "工具", "防休眠"}

CS = re.compile(r'(?<![A-Za-z0-9_])(?:L|Loc\.T)\(\s*"((?:[^"\\]|\\.)*)"')
XAML = re.compile(r"\{local:T\s+('([^']*)'|[^}]*)\}")

def unescape(s):
    return json.loads('"' + s + '"')

def keys():
    found = {}
    for f in sorted((ROOT / "src").rglob("*")):
        if f.suffix not in (".cs", ".xaml") or "/obj/" in str(f) or "/bin/" in str(f):
            continue
        src = f.read_text(encoding="utf-8")
        if f.suffix == ".cs":
            hits = [(m.start(), unescape(m.group(1))) for m in CS.finditer(src)]
        else:
            hits = [(m.start(), (m.group(2) if m.group(2) is not None else m.group(1)).strip()) for m in XAML.finditer(src)]
        for pos, k in hits:
            line = src.count("\n", 0, pos) + 1
            e = found.setdefault(k, {"key": k, "where": [], "context": src.splitlines()[line - 1].strip()[:160], "short": k in SHORT})
            e["where"].append(f"{f.name}:{line}")
    return list(found.values())

def placeholders(s):
    return len(re.findall(r"%(?:\d+\$)?@", s))

if __name__ == "__main__":
    ks = keys()
    if "--check" not in sys.argv:
        (ROOT / "Localization/keys.json").write_text(json.dumps(ks, ensure_ascii=False, indent=1), encoding="utf-8")
        print(f"{len(ks)} keys -> Localization/keys.json")
        sys.exit(0)
    tr = json.loads((ROOT / "Localization/translations.json").read_text(encoding="utf-8"))
    names = {k["key"] for k in ks}
    bad = 0
    for k in ks:
        for lang in LANGS:
            v = tr.get(k["key"], {}).get(lang)
            if not v:
                print(f"缺少翻译 [{lang}] {k['key']}  ({k['where'][0]})"); bad += 1
            elif placeholders(v) != placeholders(k["key"]):
                print(f"占位符数量不对 [{lang}] {k['key']} -> {v}"); bad += 1
    for k in tr:
        if k not in names:
            print(f"不再使用的键: {k}")
    print(f"检查完成: {len(ks)} 个键 × {len(LANGS)} 种语言, {bad} 个问题")
    sys.exit(1 if bad else 0)
