# 生命周期与生成器改进执行计划

本页是临时执行记录，本轮纳入范围的工作通过 PR 验收并合入后移除；不是已生效的 API 契约，暂定名称可在实现时调整。维护范围遵循 [工作指南](../AGENTS.md)，规范可随需求与验证结果修订。

## 已确定目标

- 最低支持 Unity 6，生成器由本仓构建并随包交付。
- 全部父子域采用同一生命周期规则：父域拥有子域，子域可以提前释放，父域释放时从最内层向外递归收尾。解析父子关系与释放责任保持一致。
- 不增加另一种“嵌套域”，也不因创建或替换域而改变其他域的默认父域。现有 `EnqueueParent` 不作为新生命周期机制的基础。
- 平级域整体替换与依赖移交暂时搁置；现有 `CreateChild` 与 `RegisterInstance` 已能满足几乎所有需求，本轮不将 W3 合入维护分支。
- 不增加 `CreateRoot`；开放 `VContainerSettings` 对运行时根域实例的设置，支持无需 Prefab 的根域。
- Settings 使用固定 Resources 资源入口，脱离 Preloaded Assets。配置资源建议位于 `Assets/VContainer/Resources/VContainerSettings.asset`，运行时资源键为 `VContainerSettings`。

## 状态与执行顺序

- [x] 核对当前注册、解析、构建、释放、Unity 根域及生成器交付实现。
- [x] 按已确定方向整理工作包、边界与验收要求。
- [x] W1：构建与释放保障、显式托管实例。
- [x] W2：统一父子域所有权。
- [ ] W3：平级域整体替换（已搁置，保留分支与 PR 记录）。
- [x] W4：运行时根域设置与固定配置资源。
- [ ] W5：Unity 6 与生成器包内交付。
- [ ] W6：完整回归、迁移说明和交付审阅。

当前推进顺序为 W1 → W2 → W4 → W5 → W6。W3 于 2026-12-09 暂时搁置，W4 从已合入的 W2 基线开展，不依赖 W3 的后继域创建或所有权移交实现。

每个 W 步骤从已验收合入的基线创建独立 `codex/` 分支，计划更新随对应步骤维护。完成实现与验证后提交 PR，记录改动、验证结果与评审结论；检查和评审通过后才 squash merge。测试通过不等同评审通过，不自行批准自己的 PR。后续依赖步骤基于前一步已通过 PR 合入的结果开展。勾选仅表示实际完成，提交 PR 与完成合入分别记录。

### W1 执行记录（2026-12-08）

- 分支：`codex/vcontainer-w1-lifecycle`；[PR #1](https://github.com/BeyondR34CH/VContainer/pull/1) 检查通过，维护者确认后 squash 合入 `809ea1d`，验收记录保留在 PR 中。
- .NET：原有 84 项通过；首批 6 个新增回归在修改前失败；修复 CI 暴露的无键查找问题后，完整测试 109 项通过。
- Unity：隔离的 Unity 6000.0.76f1 工程原样运行本仓测试并引用本仓包，Play Mode 174 项通过、0 失败、1 项上游既有忽略；包括新增的 5 个 Unity 生命周期用例和 5 个键碰撞用例。可选 UniTask/ECS 集成与 Player 构建不属于本轮验证结果。
- CI：面向 `beyondr34ch` 的 .NET PR 检查已经运行；它暴露了原有的无键查询误匹配同桶带键注册问题。补充确定性碰撞回归，其中 4 项在修复前稳定失败；首桶与后续桶均改为完整键相等判断。原有旧版 Unity 矩阵仅用于 `master`，Unity 6 矩阵在 W5 落实。

### W2 执行记录（2026-12-08）

- 分支：`codex/vcontainer-w2-scope-ownership`，基于 W1 已合入的 `809ea1d`；[PR #2](https://github.com/BeyondR34CH/VContainer/pull/2) 检查通过，维护者确认后 squash 合入 `a4c21ab`，验收记录保留在 PR 中。
- 纯 C# 与 Unity 域统一按容器关系管理子域；成功构建后登记，提前释放后解除登记，父域按兄弟逆创建顺序递归清理。子域回调重入父域释放时，父域资源等待当前子域清理完成。
- 构建中父域释放时，候选子域不能成功发布，并回滚其资源与后代；既有 LifetimeScope 的失败构建保留 GameObject 以便重试。未改动 CreateChild 通过 Awake 触发构建时的 Unity 异常传播行为。
- .NET：新增 10 项行为回归，完整测试 119 项通过；首批 7 项在修改前失败，另覆盖并发子域构建的完整登记。
- Unity：隔离的 Unity 6000.0.76f1 工程运行本仓测试并引用本仓包，Play Mode 194 项通过、0 失败、1 项上游既有忽略；Edit Mode 新增的重入释放用例 1 项通过。显式 Dispose 的销毁请求在容器完成清理后处理，避免编辑模式提前销毁。可选 UniTask/ECS 集成与 Player 构建尚未验证。

### W3 搁置记录（2026-12-09）

- 维护者认为现有 `CreateChild` 与 `RegisterInstance` 已能满足几乎所有需求，暂时搁置 W3。
- 实现保留在 `codex/vcontainer-w3-scope-replacement` 分支与 [PR #3](https://github.com/BeyondR34CH/VContainer/pull/3)，PR 使用 `deferred` label 标记，保留功能标题。暂不合入维护分支，也不作为后续步骤的依赖；下方 W3 方案仅保留作历史规划参考。

### W4 执行记录（2026-12-09）

- 分支：`codex/vcontainer-w4-root-settings`，从已验收合入的 W2 基线 `a4c21ab` 独立实施根域设置与固定配置资源；[PR #4](https://github.com/BeyondR34CH/VContainer/pull/4) 检查通过，维护者于 2026-12-09 验收后 squash 合入 `1807370`。
- `VContainerSettings.RootLifetimeScopeInstance` 只登记已构建独立根，无 Settings 资产或 Prefab 也可用；`Build(parent)` 显式指定本次父域，`Build(null)` 绕过默认父域。切换根引用不释放旧域，也不隐式持久化手动根；旧域清理按对象身份解除登记。
- Settings 通过固定 Resources 键加载，不再由 OnEnable 或 Preloaded Assets 决定实例。Prefab 自动根先构建、后登记和激活；失败回滚候选。Editor 菜单在固定路径创建或保 GUID 迁移，检查同名资源键与目标冲突，保留无关预加载条目。
- .NET 119 项通过。Unity 6000.0.76f1 隔离工程引用本仓包，Play Mode 206 项通过、0 失败；跳过 1 项上游既有忽略和 2 项仅面向 Windows Player 的启动用例。Edit Mode 11 项通过，包含 Domain Reload 开启和关闭时各两次真实进出 Play Mode。
- Windows x64 Mono Player 实际构建并运行：12 项运行时根域用例、2 项 Resources 自动启动与跨场景持久化用例全部通过；预加载列表为空。Unity CLI 当前仅支持 Editor 测试模式，Player 使用 Editor 官方 `-runTests -testPlatform StandaloneWindows64` 命令执行。可选 UniTask/ECS、IL2CPP 与其他 Player 平台尚未验证；Unity 6 CI 矩阵仍在 W5 落实。

### W5 执行记录（2026-12-09）

- 分支：`codex/vcontainer-w5-unity6-generator`，基于 W4 已验收合入的 `1807370`；已提交 [PR #5](https://github.com/BeyondR34CH/VContainer/pull/5)，待检查与维护者验收。Unity 验证基线选用 `6000.0.76f1`，实施生成器包内交付与 Unity 6 测试配置。
- 按维护者反馈收敛实现：删除新增的独立测试项目、PowerShell 脚本和包内生成器检查菜单及自动钩子。生成器用例并入 `VContainer.StandaloneTests`，构建与复制复用现有生成器 csproj。DLL 和 Settings 变更由使用方手动同步，不提供迁移功能；同步移除 W4 的 Settings 迁移与兼容检查，仅保留固定路径创建入口。
- UPM 包保留单个增量生成器及稳定导入元数据，沿用正常构建和复制流程。移除为 DLL 二进制一致性添加的 `global.json`、`.gitattributes`、专用构建属性及 CI 比较；通过构建与行为测试验证，不要求不同构建的 DLL 逐字节相同。
- [上一轮 CI](https://github.com/BeyondR34CH/VContainer/actions/runs/48137133744) 已通过：`StandaloneTests` 125 项、Edit Mode 8 项、Play Mode 208 项及 3 项预期跳过。移除二进制一致性约束后，以本机默认 SDK 正常构建复制 DLL，125 项 .NET 测试与 2 项 Unity 生成注入、反射回退测试通过，待 PR CI 复核。
- Windows x64 IL2CPP Player、High stripping 已验证生成注入与反射回退 2 项通过，编译器 DLL 未在运行时加载。可选 UniTask/ECS、其他 Player 平台未验证；未执行发布。

## W1：构建、释放与托管实例

入口：[Container](../VContainer/Assets/VContainer/Runtime/Container.cs)、[ContainerBuilder](../VContainer/Assets/VContainer/Runtime/ContainerBuilder.cs)、[释放集合](../VContainer/Assets/VContainer/Runtime/Internal/CompositeDisposable.cs)、[注册扩展](../VContainer/Assets/VContainer/Runtime/ContainerBuilderExtensions.cs)。

当前释放遇到首个异常即中断，构建回调失败也没有完整回滚。先补齐局部清理机制，再在其上实现域所有权：

- 构建失败释放本次已接管和新创建的资源；保留原始失败，清理失败另行汇总。
- 释放继续处理其余对象与回调，最终报告异常；重复释放幂等，缓存、诊断和域登记完成收尾。
- 保留既有释放回调中解析依赖的能力，并收尾此时产生的托管资源；已完成释放的容器不再可用。重入释放、构建中释放和并发首次解析需要明确处理，避免重复登记或遗漏。
- 保持 `RegisterInstance` 默认借用语义，增加显式托管选项。注册时仍由调用者持有；进入 Build 时，构建过程接管明确托管的现有实例，成功或失败都负责其最终释放。同一托管注册不能重复交给多个构建消费。
- 现有实例未被解析也应释放；普通工厂仍懒创建，不为了加入释放列表而执行未使用的工厂。同一对象通过多个服务映射使用时，只登记一次释放责任。

验收覆盖未解析实例、借用实例、懒工厂、多服务映射、重复与重入释放、多个清理异常、释放回调解析以及构建失败。不会把构建回调中的外部副作用宣称为可自动撤销。

## W2：统一父子域生命周期

入口：[Container.CreateScope](../VContainer/Assets/VContainer/Runtime/Container.cs)、[LifetimeScope](../VContainer/Assets/VContainer/Runtime/Unity/LifetimeScope.cs)。

所有现有创建入口共同建立父域对子域的持有关系，包括纯 C# 域与 Unity 域。成功构建才形成有效的子域；构建失败不在父域遗留记录。子域提前释放时从父域解除登记；父域释放先递归处理尚存子域，再处理自身资源，某个子域失败不阻止其他分支收尾。

生命周期依据容器关系，不依赖 Unity Transform 销毁顺序。Unity 的 `Dispose`、`OnDestroy` 和底层容器释放汇合到幂等清理，保证 GameObject 销毁、诊断与等待状态清理不会因释放异常被跳过。显式构建不应只依赖 Awake 初始化诊断状态，也不能重复 Build 后丢失旧容器。

这是 `CreateScope` 的行为变更，需说明父域释放后子域不可继续使用。`EnqueueParent` 的兼容去留按引用审查处理，不扩展其全局栈语义。

验收覆盖多层递归、子域提前释放、多兄弟域、创建失败、单分支释放异常，以及非活动 GameObject、直接销毁和重复退出。兄弟域之间采用确定顺序；依赖若跨兄弟域共享，必须通过明确的更长生命周期所有者表达。

## W3：平级域整体替换（搁置）

入口：[注册信息](../VContainer/Assets/VContainer/Runtime/Registration.cs)、[容器构建](../VContainer/Assets/VContainer/Runtime/ContainerBuilder.cs)、[域创建](../VContainer/Assets/VContainer/Runtime/Unity/LifetimeScope.cs)。

提供单次替换操作，暂称 `ReplaceScope`。新域保持相同父域与层级，不成为旧域子域或改动其他域的解析关系。根域登记见 W4。源域及父域必须可用，替换不与其释放或另一替换操作交错。

建议分为以下阶段，并分别定义失败结果：

1. **准备**：一次验证指定的多个移交项、对象身份和服务映射；旧域继续拥有实例。移交限于旧域直接持有的已存在实例，包括未 Resolve 的显式托管实例，不隐式取得父域或子域拥有的对象。
2. **构建**：将这些实例及需要的类型、别名、key 映射提供给新域；新域在此阶段仅借用它们。新创建的其他依赖由新域负责。旧域尚不释放，新构建的回调可以解析移交对象。
3. **提交**：新域构建成功后，一次完成全部移交项的释放责任切换、父域子域登记替换，以及必要的根域引用更新。提交阶段不执行用户回调，避免形成部分移交；提交前失败时保留旧域并清理新域，新域不得释放借用的移交对象。
4. **收尾**：提交后释放旧域及其尚存子域。该阶段不可逆，旧域清理失败不能把新域伪装成“创建失败并已回滚”。

建议提交后始终返回结果，暂定 `ScopeReplacementResult` 包含 `NewScope` 与 `CleanupErrors`：保留新域句柄，并报告旧域清理问题。提交前失败抛出异常，聚合新域回滚的清理异常；提交后的错误不再走销毁新域的失败路径。结果类型只表达此次替换，不引入通用事务框架。

移交的局部约束：

- 同一实例的多个服务映射按对象身份合并，保留所需别名、key 和集合解析行为；与新注册冲突时在提交前明确拒绝，不静默覆盖。
- 不通过移交触发尚未执行的工厂。未创建的工厂注册若新域仍需要，应在新域重新声明；迁移对象与重新注册工厂是不同操作。
- 新域中的移交项表达“沿用此实例”，不携带旧域的工厂闭包。原 Scoped 项在新域和其后续子域中的解析语义需要用行为测试固定，不能机械地复制旧 lifetime 或无说明地改成 Singleton。
- 不扫描或迁移整个依赖图。移交对象持有的旧域依赖若没有一并保留，可能在旧域释放后失效；指定移交集合的人负责包含需要继续存活的依赖，或者让其原本属于仍存活的父域。
- 旧域子树不自动随对象迁移，随旧域递归释放；需要保留子树属于额外需求，不能通过此入口暗中完成。
- 构建失败保证旧域仍拥有移交对象，不保证撤销新构建回调对共享对象、外部系统造成的副作用。

验收覆盖多项移交、未 Resolve 实例、多映射与 key、注册冲突、准备或构建失败、回滚清理异常、提交后旧域清理异常、父域递归释放，以及新旧域生命周期顺序。

## W4：根域设置与配置资源

入口：[VContainerSettings](../VContainer/Assets/VContainer/Runtime/Unity/VContainerSettings.cs)、[LifetimeScope](../VContainer/Assets/VContainer/Runtime/Unity/LifetimeScope.cs)、[Editor](../VContainer/Assets/VContainer/Editor)。

公开设置运行时 `rootLifetimeScopeInstance` 的受控入口，暂称 `RootLifetimeScopeInstance` 属性或设置方法；Prefab 配置与运行时实例必须能明确区分。复用或局部扩展现有 Create/Build 入口，使调用者可显式构建无父域实例，不增加 CreateRoot，也不靠临时替换 Settings 或压入默认父域来完成。

设置时验证对象仍存活、已经完成 Build、满足无父域的根资格；相同实例重复登记可幂等，冲突登记给出明确结果。设置引用本身不隐式释放旧域。旧域释放或销毁时，只清除仍指向自身的引用，不能误清已经登记的新域。是否由现有 Prefab 自动创建路径登记实例，也通过同一校验规则处理。

根实例设置只负责明确的登记，不推断或执行依赖移交。切换已登记根引用时不隐式释放旧域；旧域仍由调用者管理。构建另一个独立根域时必须能绕过旧根的自动父域回退，否则会错误地构建成旧域的子域。发布时机、`IsRoot` 与保留的 Prefab 自动启动行为一并测试。

配置资源改为固定资源键：

- Editor 创建入口使用固定路径，已有配置直接选中；不提供迁移、候选扫描或兼容处理，使用方手动同步原有资产。
- Runtime 通过 `Resources.Load<VContainerSettings>("VContainerSettings")` 加载，不再依赖 Preloaded Assets 或由任意资产 OnEnable 抢占单例。缺失配置时保留默认功能；需要 Settings 实例的操作给出明确缺失提示，不在 Player 中生成持久资产。
- 资源键唯一性和旧 Preloaded Assets 条目由使用方手动整理，不增加自动扫描或清理钩子。
- 区分编辑模式配置访问与运行时根引用，关闭 Domain Reload 时重置运行状态；重新进入 Play Mode、配置重新导入或销毁，不应保留失效根域或错误清除新实例。

验收包括无 Prefab 登记、重复或非法登记、根引用切换、旧根延迟销毁、缺失配置、固定路径创建、两种 Domain Reload 设置，以及实际 Player 的 Resources 加载与启动。

## W5：Unity 6 与生成器交付

入口：[包声明](../VContainer/Assets/VContainer/package.json)、[增量生成器](../VContainer.SourceGenerator)、[发布流程](../.github/workflows/release.yaml)、[测试流程](../.github/workflows/test.yaml)。

统一声明最低 Unity 6，并更新本仓 Unity 测试工程与 CI 验证范围。选定具体的 Unity 6 基线版本后记录；不把“Unity 6”解释为已经验证所有后续版本。

生成器采用现有增量后端，先在选定 Unity 6 编译器中验证加载和输出，再将单一适用 DLL 随 UPM 包交付。复用现有项目与工具完成构建、复制和验证，不另建测试项目或引入脚本运行时。产物、稳定 `.meta`、`RoslynAnalyzer` 标签、插件导入设置和源码版本一起核对。生成器不作为运行时程序集进入 Player。

迁移文档说明移除旧位置遗留的 analyzer，验证时检查重复加载；不为这项一次性迁移增加包内常驻检查。验证引用 VContainer 的程序集实际生成、编译和使用 injector，并保留不适合生成的类型的反射回退。不因 Unity 只交付一个后端而自动删除仍有独立 .NET 用途的代码或构建入口。

验收包括干净包导入、增量编译、旧 analyzer 手动整理说明、生成与诊断用例、运行时注入，以及 Player 构建中的裁剪与加载结果。CI 覆盖维护分支、.NET 用例与选定 Unity 6 环境；不为 DLL 二进制一致性新增维护约束。

## W6：回归与交付

- 实现期间在 [共享测试](../VContainer/Assets/Tests) 与 [Unity 测试](../VContainer/Assets/Tests/Unity) 增加行为用例，按工作包先运行相关测试，再执行完整回归。
- 核对所有权和注册映射的可观察语义、Unity 生命周期与 Player 结果；尚未运行的环境保留为待验证，不以文档或编译通过代替。
- 同步公共 API 注释、[使用文档](../website/docs) 与迁移说明，明确统一父子释放、显式托管实例、运行时根登记和 Settings 迁移的行为变化；不把搁置的 W3 作为本轮交付能力。
- 审阅生成产物、序列化元数据、最低版本和 CI 配置，按变更目的组织提交，完成工作包后再更新本页状态。

待验证项：Unity 6 具体基线、包内 analyzer 作用范围，以及根登记与配置迁移接口。执行时依据用例收敛方案。
