# VbeComplete

Windows 上给 **VBA 编辑器（VBE）** 用的代码补全与输入辅助工具，常驻托盘。
支持 Microsoft Office（Excel / Word / PowerPoint）与 WPS，靠 COM 读 VBE 里的代码、
靠键盘钩子接管按键，不往 VBE 里注入任何东西。

## 功能

**候选补全**
- 名词 / 过程名 / 变量 / 控件 / 类型名全工程补全，模糊匹配（整块连续优先、词边界加成、大小写加成）
- 当前过程 / 本模块的声明优先，最近用过的名字优先
- `对象.` 之后默认让位给 VBE 自己的成员列表；需要时也可以由本工具出（`MEMBER_POPUP`）
- 名字打全自动收窗；不打断打字、不让候选窗压住 VBE 自己的提示窗

**输入辅助**
- 关键字后补空格、过程名后补 `()`、括号 / 引号自动配对（仅半角；输入法在中文标点档时不干预）
- 回车自动缩进、块收尾自动补 `End Sub` / `Next` / `Loop`
- 退格一次删整行空白 / 删成对的空括号
- `Else` / `Case` 等分支的缩进对齐

**快捷键**

| 按键 | 作用 |
| --- | --- |
| `Ctrl+Space` | 强制弹候选（不受 `MEMBER_POPUP` 影响） |
| `Shift+↑/↓` | 在候选列表里上下移动 |
| `Ctrl+↑/↓` | 跳到本过程最后一个 `Dim` 行 / 收尾行上方最后一条代码 |
| `Ctrl+/` | 批量注释 / 取消注释（有选区 = 选中的几行） |
| `Ctrl+D` | 复制当前行（有选区 = 选中的几行）到下方 |
| `Ctrl+K` | 删除当前行（有选区 = 选中的几行） |
| `Ctrl+Shift+Enter` | 在当前行上方插入新行 |
| `Ctrl+Q` | 代码片段窗 |

以上每一条都能在「设置…」里单独关掉，关掉后按键原样还给 VBE。

**快捷收纳盒（原 QuickBox，已合并进来）**
- 主界面（托盘「设置…」/ `--settings`）顶部按板块切换：**VBE 补全**（常用 / 快捷键 / 候选 / 外观 / 词库）
  与 **快捷收纳盒**（收纳项），以后新增功能直接往后加板块
- 「快捷收纳盒」板块可直接管理收纳项：打开收纳盒、添加应用 / 文件夹 / 文件、新建分组、识别本机应用、
  上移 / 下移、重命名、启动参数、更换图标、提取图标、移除；改动即时保存，和 `Ctrl+X` 的小窗读同一份数据
- 按 `Ctrl+X` 全局唤出 / 收起（也可点主界面上方的「打开收纳盒 (Ctrl+X)」）：把常用的**软件 / 文件夹 / 文件**收进一个小窗口，双击图标即打开
  （打开项目 / 以管理员身份运行 / 打开所在位置后窗口都**不会**自动收起，只有 `Ctrl+X`、`Esc` 或右上角按钮才会收起）
- 小窗是普通窗口，**不会一直置顶**：切到别的程序后它会被正常盖住；此时再按 `Ctrl+X` 会先把它提到前面，
  已在前台时按 `Ctrl+X` 才收起；**小窗打开期间会在 Windows 任务栏显示图标**，收起后图标随之消失
- 不往托盘加菜单项也不加图标；`Esc` 返回上一层 / 隐藏（分组里先回主界面，主界面再按才隐藏）、
  `Ctrl+F` 聚焦搜索框、`Enter` 或双击打开选中项、`↑/↓` 移动
- 右上角「添加」可选应用程序 / 文件夹 / 文件，也支持把文件、文件夹直接拖进窗口
- **分组**（像手机桌面上的文件夹）：顶栏「新建分组」或「添加 → 新建分组…」，主界面上每组渲染成一张
  带 2×2 缩略图和数量角标的卡片，双击卡片进入、点左上角箭头或 `Esc` 返回；卡片右键可重命名 / 上移 / 下移 /
  解散分组（组内项目回到主界面，不删除）；项目右键「移入分组「X」」/「新建分组并放入…」/「移出分组」，
  在分组里添加的新项目自动放进该组；主界面搜索时分组内的项目也会被搜到
- **一键识别本机已安装应用**：小窗「添加 → 识别本机已安装应用…」或主界面「识别本机应用…」，扫描开始菜单
  快捷方式与卸载注册表（去重、过滤卸载器 / 运行库 / 系统组件等噪声），列出应用名 / 版本 / 来源 / 状态 / 位置，
  可搜索、全选 / 全不选，已在收纳盒里的标「已在收纳盒」且默认不勾选；底部可选导入到哪个分组（或直接放主界面），
  一次把勾选的应用全部导入（图标自动提取）
- 卡片右键：以管理员身份运行（.exe）、打开所在位置、更换图标、从文件提取图标、重命名、编辑启动参数、
  移入 / 移出分组、上移 / 下移、移除；分组卡片右键：打开、重命名、上移 / 下移、解散分组
- **拖拽排序**：在小窗里按住卡片拖动即可调整顺序，拖动时有图标虚影和蓝色插入位置指示线；同类卡片之间互换位置，
  主界面里把项目拖到分组卡片上可直接放进该分组，分组卡片之间也能互相拖动排序；拖到列表上下边缘会自动滚动，`Esc` 取消拖拽
- 自带 500 个图标，和原版 QuickBox 一样放在 exe 旁边的 `icons\` 文件夹（不打包进 exe）；自定义图片也可以直接丢进去
- 右键齿轮：开机自启（与 VbeComplete 共用同一项）；小窗不会因为失焦而自动隐藏，只有 `Ctrl+X`、`Esc` 或关闭按钮才会收起
- 收纳列表存在 `%AppData%\QuickBox\data.json`（每次保存自动留 `data.json.bak` 备份，提取的图标在 `%AppData%\QuickBox\data\icons\`），与独立版 QuickBox 数据通用
- 小窗的 `Esc` 由宿主已有的全局键盘钩子兜底转发（前台是收纳盒主窗口时才接）：合并后收纳盒跑在 WinForms
  消息循环上，中文输入法会把发往 WPF 窗口的 `Esc` keydown 拦掉，单靠 WPF 的 `PreviewKeyDown` 收不到

## 构建

需要 .NET 10 SDK。

```
build.bat
```

产物在 `dist\`：`VbeComplete.exe`（启动壳）+ `VbeComplete.dll`（程序本体）+
`VbeComplete.deps.json` / `VbeComplete.runtimeconfig.json`，以及 `app.png` 和 `icons\`
图标库（500 个 PNG）。框架依赖发布，不打包 .NET 运行时；发布时会自动从 `src\QuickBox\`
拷图标，迁移时把整个 `dist` 文件夹一起带走即可。
双击 `run-cs.bat` 启动，`stop-cs.bat` 结束；发布时报 "Access denied" 说明旧进程还占着
`dist\VbeComplete.exe`，先 `stop-cs.bat`。

## 首次使用

1. 启动后托盘出现图标，双击 = 打开设置。
2. 托盘右键 →「允许访问 VBA 工程（WPS / Office）」：WPS 默认关着 VBE 的自动化访问
   （`AccessVBOM=0`），不打开这个开关，工具在 WPS 里看起来"完全没反应"。写的是
   HKCU，不需要管理员。
3. 托盘右键 →「开机自动启动」按需勾选。

## 配置

`settings.example.ini` 是模板（每一项都注释着），程序**不会**自动读它 —— 要改就把
它复制成同目录下的 `settings.ini`，改完重启；或者在「设置…」界面里改，那部分即时生效。
优先级：环境变量（`VBECOMPLETE_` + 键名）> `settings.ini` > 代码默认值。

运行时会用到这几个文件（首次运行自动生成，都在 exe 所在目录或 `settings.ini` 同目录）：

| 文件 | 内容 |
| --- | --- |
| `keywords-cs.db` | 关键字词库，表 `keywords(word, wants_space, enabled)` |
| `functions-cs.db` | 函数 / 类型词库，表 `functions(word, kind, wants_parens, enabled)` |
| `snippets-cs.db` | 代码片段库 |
| `recent.json` | 最近使用过的名字（排序用） |
| `autostart.txt` | 开机自启的用户意图（1/0） |

词库推荐在「设置…→ 词库」里改（支持一行一个批量粘贴，改完立刻生效）；外部用
DB Browser for SQLite 之类的工具改也可以，那种改法要重启程序。

## 结构

同一个项目（`src/VbeComplete.csproj`），源码按功能区放进两个文件夹，共用入口 / 宿主 / 基础设施留在 `src/` 根目录：

```
src/
  VbeCompletion/       「VBA 提示词 / VBE 补全」功能区
    Engine.cs / Rules.cs / Parser.cs / Scope.cs / Fuzzy.cs   补全触发、规则、词法与作用域、模糊匹配
    VbeBackend.cs / ComCtx.cs / ComCall.cs / CaretMapper.cs  VBE COM 读取与上下文、行列↔字符换算
    Editing.cs / Commands.cs / HotkeyMap.cs / Switches.cs    输入辅助（缩进 / 配对 / 收尾）、快捷键命令与开关
    PopupForm.cs / Recent.cs / BuiltinTables.g.cs / VbaBuiltins.cs   候选窗、最近使用排序、内建词表
    SnippetForm.cs / SnippetStore.cs / VbaTrust.cs           代码片段窗（Ctrl+Q）、片段库、VBA 工程访问信任
    WordBank.cs / WordLibrary.cs / WordEditForm.cs           关键字 / 函数词库与编辑窗口
  QuickBox/            「快捷收纳盒」功能区
    MainWindow.xaml(.cs) / Views/ / Themes/   收纳盒小窗与弹窗、样式主题（WPF）
    Models/ / Services/                     数据模型与本地服务
      Services/InstalledAppScanner.cs       扫描开始菜单 + 卸载注册表得到已安装应用清单（带去重与噪声过滤）
    QuickBoxHost.cs                         把 WPF 收纳盒挂进 WinForms 主循环：Ctrl+X 热键、按需建窗、Esc 兜底转发、退出清理
    SettingsForm.QuickBox.cs                主界面「快捷收纳盒」板块（收纳项 / 分组增删改，直接读写 data.json）
    QuickBoxIconPickerForm.cs               主界面「更换图标…」用的 WinForms 图标库选择框
    QuickBoxInstalledAppsForm.cs            「识别本机已安装应用」对话框（WinForms，勾选 / 搜索 / 选分组 / 批量导入）
    icons/ / app.png                        自带 500 个图标与小窗 Logo（发布时拷到 exe 旁边）
  Program.cs / App.cs     程序入口、单实例、托盘与主循环（串起两个功能区）
  Settings.cs / SettingsForm.cs   配置读写与主界面外壳（顶部分板块：VBE 补全 / 快捷收纳盒）
  Native.cs / Sqlite.cs / AutoStart.cs / IconAssets.cs / InfoBox.cs / UiTheme.cs / TrayPin.cs   两边共用的基础设施
settings.example.ini   配置模板
build.bat / run-cs.bat / stop-cs.bat
性能开销清单.md         CPU / 内存开销的逐项账目
```

注：目录只是源码存放位置的划分，两个功能区仍在同一个程序集里，C# 命名空间保持 `VbeComplete` / `QuickBox` 不变。

关键分层：键盘钩子线程只做纯字符串判断（一次 COM 都不许碰），补全逻辑在 UI 线程上
通过 COM 读 VBE 快照，候选窗是自绘的无焦点窗口（不抢焦点、不打断输入）。

## 注意

- 只在 VBE 代码窗格获得焦点时工作，其他窗口一律不接管按键。
- 补全依赖 COM 读工程，宿主卡死或正在退出时会主动退避，不会把键盘一起拖住。
- 仓库里不含任何运行时数据（见 `.gitignore`）。
