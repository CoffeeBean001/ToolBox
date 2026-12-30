# ToolBox（小工具集合）

Windows 上常驻托盘的**多工具小工具合集**。每个子工具在源码里拥有独立的文件夹，共用部分集中在 `Common/`；所有运行数据都放在程序所在目录（`dist\`）或各自的用户数据目录，不污染仓库根目录。

目前包含两个工具模块：

1. **VBA 提示词（VBE 补全与输入辅助）**：给 Excel / Word / PowerPoint / WPS 的 VBA 编辑器提供代码补全、关键字后补空格、括号引号自动配对、回车缩进与块收尾等。靠 COM 读 VBE 代码、键盘钩子接管按键，不往 VBE 里注入任何东西。
2. **快捷收纳盒（QuickBox）**：按 `Ctrl+X` 唤出的小窗，把常用的软件 / 文件夹 / 文件收进卡片里，支持分组、拖拽排序、一键识别本机已安装应用。

## 目录结构（一个项目，按模块彻底分离）

```
ToolBox.slnx               解决方案（引用 src\ToolBox.csproj）
settings.example.ini       配置模板（程序不自动读它；复制到 dist\settings.ini 或直接在设置界面改）
build.bat / run-cs.bat / stop-cs.bat   构建发布、启动、停止脚本
性能开销清单.md             CPU / 内存开销逐项账目
dist\                      发布产物 + 运行时数据（git 忽略，整个文件夹拷走即用）
src\                       唯一工程文件 ToolBox.csproj 放在 src 根目录，源码只进下面三个文件夹：
  Common\                  整体项目与共用部分（与具体子工具无关或串起各模块的代码）
    Program.cs / App.cs        程序入口（单实例）、托盘与消息循环（串起各功能模块）
    Settings.cs / SettingsForm.cs   共用配置读写与主界面外壳（顶部模块切换页签）
    AutoStart.cs / Native.cs / Sqlite.cs / IconAssets.cs / UiTheme.cs / InfoBox.cs / TrayPin.cs   共用基础设施
    app.ico / app.manifest     程序主图标与 DPI 清单
    tools\make-icon.py         生成 app.ico 的脚本
  VbeCompletion\           「VBA 提示词」子项目（独立一个文件夹）
    Engine.cs / Rules.cs / Parser.cs / Scope.cs / Fuzzy.cs   补全触发、规则、词法与作用域、模糊匹配
    VbeBackend.cs / ComCtx.cs / ComCall.cs / CaretMapper.cs  VBE COM 读取与上下文、行列↔字符换算
    Editing.cs / Commands.cs / HotkeyMap.cs / Switches.cs    输入辅助、快捷键命令与开关
    PopupForm.cs / Recent.cs / BuiltinTables.g.cs / VbaBuiltins.cs   候选窗、最近使用、内建词表
    SnippetForm.cs / SnippetStore.cs / VbaTrust.cs           代码片段窗（Ctrl+Q）、片段库、VBA 工程访问信任
    WordBank.cs / WordLibrary.cs / WordEditForm.cs           关键字 / 函数词库与编辑窗口
  QuickBox\                「快捷收纳盒」子项目（独立一个文件夹）
    MainWindow.xaml(.cs) / Views\ / Themes\   收纳盒小窗与弹窗、样式主题（WPF）
    Models\ / Services\                     数据模型与本地服务（含 InstalledAppScanner.cs）
    QuickBoxHost.cs                         把 WPF 收纳盒挂进 WinForms 主循环（Ctrl+X 热键、Esc 兜底、退出清理）
    SettingsForm.QuickBox.cs                主界面「快捷收纳盒」板块（收纳项 / 分组增删改，直接读写 data.json）
    QuickBoxIconPickerForm.cs / QuickBoxInstalledAppsForm.cs   图标库选择框、识别本机应用对话框
    icons\ / app.png                        自带 500 个图标与小窗 Logo（发布时拷到 exe 旁边）
```

注：目录是源码存放位置的划分，两个工具仍在同一个 `ToolBox` 程序集里编译运行（共用托盘和一套主循环），命名空间统一为 `ToolBox`（收纳盒 WPF 部分沿用 `QuickBox` 子命名空间）。

## 模块一：VBA 提示词（VBE 补全）

**候选补全**
- 名词 / 过程名 / 变量 / 控件 / 类型名全工程补全，模糊匹配（整块连续优先、词边界加成、大小写加成）
- 当前过程 / 本模块的声明优先，最近用过的名字优先
- `对象.` 之后默认让位给 VBE 自己的成员列表；需要时也可以由本工具出（`MEMBER_POPUP`）
- 名字打全自动收窗；不打断打字、不让候选窗压住 VBE 自己的提示窗

**输入辅助**
- 关键字后补空格、过程名后补 `()`、括号 / 引号自动配对（仅半角；输入法在中文标点档时不干预）
- 回车自动缩进、块收尾自动补 `End Sub` / `Next` / `Loop`
- 退格一次删整行空白 / 删成对的空括号；`Else` / `Case` 等分支的缩进对齐

**快捷键**（每条都能在设置里单独关掉）

| 按键 | 作用 |
| --- | --- |
| `Ctrl+Space` | 强制弹候选（不受 `MEMBER_POPUP` 影响） |
| `Shift+↑/↓` | 在候选列表里上下移动 |
| `Ctrl+↑/↓` | 跳到本过程最后一个 `Dim` 行 / 收尾行上方最后一条代码 |
| `Ctrl+/` | 批量注释 / 取消注释 |
| `Ctrl+D` | 复制当前行 / 选中行到下方 |
| `Ctrl+K` | 删除当前行 / 选中行 |
| `Ctrl+Shift+Enter` | 在当前行上方插入新行 |
| `Ctrl+Q` | 代码片段窗 |

## 模块二：快捷收纳盒（QuickBox）

- 设置界面顶部切到 **「快捷收纳盒」** 板块可管理收纳项（添加应用 / 文件夹 / 文件、新建分组、识别本机应用、排序、重命名、启动参数、更换图标、提取图标、移除等），改动即时保存。
- 按 `Ctrl+X` 全局唤出 / 收起（也可点设置页「打开收纳盒 (Ctrl+X)」）：**双击图标打开项目，打开后窗口不自动收起**。
- 小窗是普通窗口、**不会一直置顶**；打开期间**在 Windows 任务栏显示图标**，收起后图标消失。切到别的程序被盖住后再按 `Ctrl+X` 会把它提回前台，已在前台时按 `Ctrl+X` 才收起。
- **分组**：像手机桌面文件夹一样收纳同类项目（2×2 缩略图 + 数量角标，双击或回车进入，`Esc` 或左上角箭头返回），支持「移入 / 移出 / 新建分组并放入 / 解散分组」。
- **一键识别本机已安装应用**：扫描开始菜单快捷方式与卸载注册表（自动去重、过滤卸载器 / 运行库噪声），勾选后批量导入到指定分组。
- **拖拽排序**：小窗内按住卡片拖动调整顺序；主界面把项目拖到分组卡片上直接进组，拖到边缘自动滚动，`Esc` 取消。
- 自带 500 个图标放在 exe 旁边的 `icons\` 文件夹；自定义图片也可以丢进去。
- `Esc` 由全局键盘钩子兜底转发（仅当收纳盒主窗口在前台时接管），避免中文输入法在 WinForms 消息泵里吞掉 WPF 窗口的 Esc。

## 构建与运行

需要 .NET 10 SDK（框架依赖发布，机器上装有 .NET 10 桌面运行时即可运行）。

```
build.bat
```

产物在 `dist\`：`ToolBox.exe`（启动壳）+ `ToolBox.dll`（程序本体）+ `ToolBox.deps.json` / `ToolBox.runtimeconfig.json` + `app.png` + `icons\`（500 个图标）。`run-cs.bat` 启动，`stop-cs.bat` 停止；发布报 "Access denied" 说明旧进程占着 exe，先运行 `stop-cs.bat`。

## 首次使用与配置

1. 启动后右下角托盘出现图标，双击或右键 →「设置…」打开设置界面。
2. 使用 VBA 提示词时，托盘右键 →「允许访问 VBA 工程（WPS / Office）」（WPS 默认关闭 `AccessVBOM`，写 HKCU 免管理员）。
3. 托盘右键 →「开机自动启动」按需勾选（与快捷收纳盒共用同一项自启设置）。

**运行数据位置**：除快捷收纳盒自己的数据外，所有运行时文件都在 **exe 所在目录（`dist\`）**，不再往仓库根目录写：

| 文件（均在 `dist\` 下） | 内容 |
| --- | --- |
| `settings.ini` | 当前生效的 VBA 提示词配置（`settings.example.ini` 是模板） |
| `keywords-cs.db` / `functions-cs.db` / `snippets-cs.db` | 关键字词库 / 函数与类型词库 / 代码片段库（SQLite） |
| `recent.json` / `autostart.txt` / `firstrun.txt` / `trust-off.txt` | 最近使用排序 / 自启意图 / 首次运行标记 / VBA 信任关闭标记 |

环境变量前缀为 `TOOLBOX_`（如 `TOOLBOX_HOME`、`TOOLBOX_AUTO_SPACE`；同时兼容旧的 `VBECOMPLETE_` 前缀）。
快捷收纳盒的数据单独存在 `%AppData%\QuickBox\data.json`（自动留 `data.json.bak`，提取的图标在 `%AppData%\QuickBox\data\icons\`），与独立版 QuickBox 数据通用。

## 注意

- VBA 提示词只在 VBE 代码窗格获得焦点时工作，其他窗口一律不接管按键。
- 补全依赖 COM 读工程，宿主卡死或正在退出时会主动退避，不会把键盘一起拖住。
- 仓库里不含任何运行时数据（见 `.gitignore`）。
