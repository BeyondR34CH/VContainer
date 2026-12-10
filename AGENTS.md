# VContainer fork 工作指南

本仓库在 `beyondr34ch` 分支维护 VContainer 的低频补丁，范围是日常维护、缺陷修复，以及按维护者需求进行的小幅个性化修改与扩展。保留上游结构，使补丁容易理解、验证、回退和与上游比较；架构重构、全面现代化和批量风格调整不属于日常补丁范围。

本指南可随实际需求与验证结果调整，调整时说明维护目标和变更理由，不将现有规范作为冻结设计的约束。

本仓为个人使用的 fork，API 和配置约定可以直接调整。除非有明确需求，不提供迁移、双轨兼容或自动整理旧配置的机制；资源与 DLL 由使用者手动同步。

## 职责与修改入口

VContainer 负责 DI 注册、解析、依赖所有权与释放、Unity 作用域集成，以及自身 Source Generator 的构建与分发。

生命周期与封装边界的调整应形成清晰的公开契约，使使用者能够直接表达注册、初始化与释放需求。扩展围绕明确需求设计，保持范围适度，不预先建设通用框架。

| 修改对象 | 入口 |
|---|---|
| UPM 包与容器实现 | [包目录](VContainer/Assets/VContainer)、[Runtime](VContainer/Assets/VContainer/Runtime) |
| Unity 域、根域设置与编辑器集成 | [Runtime/Unity](VContainer/Assets/VContainer/Runtime/Unity)、[Editor](VContainer/Assets/VContainer/Editor) |
| 生成器与产物构建 | [SourceGenerator](VContainer.SourceGenerator)、[Roslyn3](VContainer.SourceGenerator.Roslyn3)、[发布流程](.github/workflows/release.yaml) |
| 行为测试 | [共享用例](VContainer/Assets/Tests)、[Unity 用例](VContainer/Assets/Tests/Unity)、[.NET 测试项目](tests/VContainer.StandaloneTests/VContainer.StandaloneTests.csproj) |
| 使用契约与说明 | [使用文档](website/docs)、[生成器接入](website/docs/optimization/source-generator.mdx) |

## 补丁方式

1. 确认本仓分支、工作区与暂存区状态，阅读相关实现、测试和用法。保留已有工作与 stash，不自动恢复旧方案。
2. 用最小复现区分上游既有行为、缺陷与本 fork 的需求，明确修改后的可观察行为和兼容性影响，再确定实现。
3. 在原有职责内完成局部修改，配套行为测试及必要文档。公共 API 可以按需求调整，同步维护本仓用法与示例，说明使用者需要调整的调用或配置；有明确兼容需求时再说明兼容层的用途与移除条件。
4. 审阅完整差异，按影响范围验证，并记录实际结果与尚未验证的环境。

代码和文档修改均以 VContainer 自身为风格基准。代码沿用所在目录的命名、格式、语言版本和依赖方式；同类声明的注释形式与内联标记参照邻近代码。文档沿用相邻页面的语言、术语、章节组织与示例写法。保持核心容器与 Unity 集成的依赖方向；依赖、编译器或最低支持版本的调整需要有任务依据，并同步声明与验证范围。

每个补丁围绕一个目的组织，避免夹带目录整理、无关修复或全库格式化。上游同步按需要选取，核对补丁重叠及行为差异；不因开展本地维护而自动升级到上游最新版本。保留上游许可证与来源说明。

优先复用已有工具、构建流程和测试入口；新增测试先放入职责相符的现有测试程序集。只有现有入口无法合理承载时，才增加项目、脚本或包内机制，并说明必要性。一次性验证和迁移检查不默认转化为需要长期维护的菜单、自动钩子或通用框架。

## 行为契约与测试

测试优先覆盖使用者通过注册、解析、创建与释放能够观察的行为，不绑定私有方法或内部数据结构。访问级别由生产职责决定：实现细节保持 `private`，模块协作使用合理的 `internal`，保留程序集之间已有的 `InternalsVisibleTo`。涉及的成员若仅为测试扩大可见性，应收窄；确需独立验证的职责或依赖应提取清楚的边界，而不是增加测试专用入口。

生命周期修改先写清所有权与生效时机：谁创建、谁借用、谁最终释放，以及成功和失败后调用方还能做什么。涉及跨域转交时，区分解析关系与释放责任；涉及外部实例或单例时，区分实例已存在、已经解析和容器已经接管。这些是设计时需要回答的问题，不代表现有 API 已提供对应能力。

从本次契约选择回归用例，例如未解析实例的释放、重复释放、转交前后的释放责任、构建失败或清理异常后的状态。Unity 用例还应观察相关 GameObject、根域或默认父域状态，必要时等待真实销毁时机。测试清理自身创建的对象并恢复修改的共享状态，避免失败污染后续用例。无需为每个补丁枚举无关场景。

源码注释解释不易从代码推断的理由与约束；API 文档说明调用条件、所有权、失败和释放行为。fork 维护说明使用中文，已有上游文档和代码注释沿用所在文件语言，不做整篇翻译。契约就近维护，Git 记录修改经过与验证结果。

## 按范围验证

以下命令从本仓根目录执行，使用当前配置的工具链；缺少环境时说明限制，不为跑通检查而顺带升级项目。

- 容器核心：在共享用例中增加回归，运行 `.NET` 测试。该项目排除 Unity 用例并引用增量生成器，不能代替 Unity 行为验证。

  ```powershell
  dotnet test -c Debug ./tests/VContainer.StandaloneTests
  ```

- Unity 集成：最低支持 Unity 6，当前测试基线为 6000.0.76f1。使用 [VContainer 测试工程](VContainer)，按其项目配置与 [测试流程](.github/workflows/test.yaml) 运行受影响用例；对象生命周期和 PlayerLoop 行为在 Play Mode 验证。涉及序列化资源时通过 Editor 修改并保留 `.meta`。
- Source Generator：修改共享代码时构建两个生成器，补充受影响的生成、诊断或注入用例。按实际交付方式同步产物与导入配置，验证源码和 DLL 对应、Unity 能加载正确版本且不会重复执行；构建成功不等于接入成功。

  ```powershell
  dotnet build -c Release ./VContainer.SourceGenerator
  dotnet build -c Release ./VContainer.SourceGenerator.Roslyn3
  ```

  修改后运行 `dotnet build -c Release ./VContainer.SourceGenerator -t:CopyToUnityPackage` 同步包内 DLL；生成、诊断和增量用例在现有 `VContainer.StandaloneTests` 中运行。以常规构建和实际生成、注入行为验证交付，不要求不同构建环境产出逐字节相同的 DLL。保留 DLL 的稳定 `.meta`，不向 Unity 包同时放入 Roslyn3 产物。发布版本由现有版本更新流程同步到生成器项目与 DLL。

- 性能或平台相关改动：按影响补充代表性测量或目标平台验证，不以普通功能测试替代性能、裁剪或 AOT 验证。
- 仅文档：通读契约与边界，核对链接、路径和命令来源，执行 `git diff --check`，无需运行无关测试。

核对 CI 是否实际覆盖当前维护分支和改动，不把仓库中存在 workflow 视为本次验证已通过。交付说明列出运行的检查、结果和未覆盖范围，不宣称未运行的历史兼容矩阵已验证。

## 提交与交付

提交、推送与发布按任务授权执行。提交采用 `type(scope): 描述`，描述优先中文；同一目的的实现、测试、文档和需交付的产物一起审阅，破坏兼容性的变更说明新的调用和配置要求，引用上游修复时记录来源 commit。

版本号与发布产物按实际交付需求维护，必要的差异说明随对应契约和提交维护。
