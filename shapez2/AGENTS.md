# Shapez 2 模组开发

## 游戏反编译源码

本机的 C# 反编译源码位于 `D:\project\shapez\DecompiledSource`，与本仓库同级，按程序集名分目录。例如 `Game.Content.Features.dll` 对应 `Game.Content.Features/`。核对游戏内部类型、方法签名或 Harmony 补丁时，使用与 `Shapez2ManagedDir` 指向的程序集同版本的源码。

Steam 更新游戏后，用 Git Bash 从安装目录重新导出。已验证的 `ilspycmd` 版本为 `9.1.0.7988`。Steam 库在其他位置时，将 `managed` 改为实际的 `Managed` 目录。

```bash
(
  set -e
  shopt -s nullglob
  managed='D:/Steam/steamapps/common/shapez 2/shapez 2_Data/Managed'
  stage='D:/project/shapez/DecompiledSource.refresh'
  dlls=("$managed"/*.dll)
  if ((${#dlls[@]} == 0)); then
    printf '在 %s 找不到程序集\n' "$managed" >&2
    exit 1
  fi

  mkdir -- "$stage"
  for dll in "${dlls[@]}"; do
    name=${dll##*/}
    name=${name%.dll}
    ilspycmd --disable-updatecheck -p -r "$managed" -o "$stage/$name" "$dll"
    test -s "$stage/$name/$name.csproj"
  done
)
```

导出成功后，把旧 `DecompiledSource` 移到本仓库的 `.codex/trash/`，再把 `DecompiledSource.refresh` 改名为 `DecompiledSource`。如果旧目录里有 `_TextAssets`，将它移入新目录。其中的 JSON 来自游戏的 `resources.assets`。
