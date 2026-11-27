# ColliderForge

Unity 6 角色碰撞体制作工具。按骨骼划分网格区域，生成、拟合和编辑碰撞体，并写入 Prefab 或场景对象。

## 功能

- **五种输出**：通用碰撞体、HurtBox 受击区域、Ragdoll 布娃娃、KCC 移动胶囊、AttackHitBox 攻击形状数据。
- **自动制作**：Humanoid / Generic 模板、骨骼权重选区、多网格合并、参考网格排除。
- **形状编辑**：胶囊、盒体、球体；完整包围或分位拟合；左右镜像和手动调整。
- **检查与保存**：选区覆盖率、多姿态检查、写入差异预览、冲突检测、撤销及批量处理。
- **物理配置**：逻辑 Layer 与碰撞矩阵、受击分组、CharacterJoint 关节和布娃娃隔离预览。

## 安装

Unity **6000.5**。在 Package Manager 中选择 **Install package from git URL**，输入：

```text
https://github.com/aswwds234/ColliderForge.git
```

入口：**Tools → ColliderForge**。创建工作集 → 添加网格 → 选择区域 → 拟合形状 → 检查写入计划 → 保存。

KCC 为可选集成，需要自行安装兼容的 KinematicCharacterController。攻击形状输出为运行时查询数据，不生成物理 Collider。

## 六模型效果

图片来自实际保存的 Prefab。青色：通用碰撞；绿色：受击区域；橙色：布娃娃；紫色：移动胶囊；红色：攻击形状。

| Commando · 15 个 | Huntress · 14 个 |
|:---:|:---:|
| ![Commando 碰撞体](Documentation~/images/CommandoDualies.png) | ![Huntress 碰撞体](Documentation~/images/Huntress.png) |

| Mage · 20 个 + 2 个攻击形状 | Merc · 18 个受击 + 16 个布娃娃 |
|:---:|:---:|
| ![Mage 碰撞体与攻击形状](Documentation~/images/Mage.png) | ![Merc 受击与布娃娃碰撞体](Documentation~/images/Merc.png) |

| Loader · 48 个受击 + 1 个移动胶囊 | Beetle Queen · 33 个 |
|:---:|:---:|
| ![Loader 碰撞体与移动胶囊](Documentation~/images/Loader.png) | ![Beetle Queen 碰撞体](Documentation~/images/BeetleQueen.png) |

示例共 **165 个 Collider**。Merc 保存后重载的平地、侧撞、斜坡物理预览均通过。示例模型和 KCC 源码不随工具分发。

[详细使用说明](ColliderForge_使用说明_v1.0.txt)