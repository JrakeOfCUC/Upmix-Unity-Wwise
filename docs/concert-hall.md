# Aurelia 室内乐厅

在 Unity 2022.3.62f3c1 打开 `WwiseUpmix/Assets/Scenes/SampleScene.unity`。等待导入完成，层级里的 Aurelia 是整个厅体。场景沿用主相机、Wwise 监听器和初始音源，运行后即可看到。听音需要另外准备 [Wwise 本机插件与音库](spatial-layout/README.md)。

| 播放状态按键 | 功能 |
| --- | --- |
| Home / End | 回到前排中心 / 后楼座。两者均改变实际监听位置 |
| WASD、鼠标 | 在当前层移动、转头。地面层随座区起坡和舞台抬高 |
| V | 隐藏或恢复音源球、名称和小地图，保留声音 |
| Esc | 恢复标记并打开操作面板，可选音乐厅 B |
| 空间音源编辑中的 F1 | 俯视平面，自动隐藏反射板和楼座。Esc 返回 |

厅内净宽 16 米，纵深 24 米，高约 9.4 米。池座两区各 11 排，每排 8 席。后楼座 19 席，左右楼座各 26 席，共 247 席。前排参考点为 (0, 1, -10)，面向 +Z，楼座为 (0, 5.62, -20.38)。播放允许穿行座排和道具来比较声场。楼座听音范围限于后楼座。空间编辑仍可自由飞行。

这是原创厅体，未复刻指定场馆。乐器、墙面和反射板是视觉模型，不启动额外音源或驱动声学模拟。现有声场由所选空间布局和 Wwise 发送控制。切换预设会改变音频布置，厅体保留。

## 跨设备复现

`Assets/Aurelia.hallmap` 由 `Assets/Editor/HallMapImporter*.cs` 在导入期生成网格和材质。修改生成器后在 Unity 对该资源执行 Reimport。世界坐标以米为单位，厅体根节点保持原点，材质和听音边界使用同一坐标。无需外部模型、纹理包或运行时建模。

在仓库根目录执行以下命令。测试使用本机音库，图像检查需要图形设备。命令里的 Editor 路径可按设备调整。

```powershell
unity test WwiseUpmix --mode EditMode --filter HallPresetSmoke --editor-path D:/Unity/2022.3.62f3c1/Editor/Unity.exe --timeout 300 --output WwiseUpmix/Logs/hall-tests.xml -- -nographics -wwiseEnableWithNoGraphics
unity run WwiseUpmix -e D:/Unity/2022.3.62f3c1/Editor/Unity.exe --timeout 180 --log-file WwiseUpmix/Logs/hall-map.log --no-tail -- -executeMethod HallPreview.Render
```

查看 `WwiseUpmix/Logs/` 下的 listener、balcony、gallery、stage 和 plan 五张 JPG。前两张保留球体，后三张隐藏标记。离屏渲染不含 IMGUI。日志中搜索 `HALL_STATS` 获取 1920 × 1080、4× MSAA 下的相机渲染数据。每组连续渲染 16 次后同步读取一个像素，预热两组，再统计 11 组单次均值的中位数和第 90 百分位。此数据不包含完整游戏循环和音频，也不能直接换算成播放器帧率。
