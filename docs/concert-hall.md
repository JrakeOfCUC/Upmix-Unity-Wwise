# Aurelia 室内乐厅

![从后楼座前缘看向舞台的 Unity 实景](concert-hall/gallery.jpg)

[优化前同机位](concert-hall/baseline.jpg) · [钢琴近景](concert-hall/piano.jpg) · [俯视平面](concert-hall/plan.jpg)

在 Unity 2022.3.62f3c1 打开 `WwiseUpmix/Assets/Scenes/SampleScene.unity`。等待导入完成，层级里的 Aurelia 是整个厅体。场景沿用主相机、Wwise 监听器和初始音源，运行后即可看到。听音需要另外准备 [Wwise 本机插件与音库](spatial-layout/README.md)。

| 播放状态按键 | 功能 |
| --- | --- |
| Home / End | 回到前排中心 / 后楼座。两者均改变实际监听位置 |
| WASD、鼠标 | 在当前层移动、转头。地面层随座区起坡和舞台抬高 |
| V | 隐藏或恢复音源球、名称和小地图，保留声音 |
| Esc | 恢复标记并打开操作面板，可选音乐厅 B |
| 空间音源编辑中的 F1 | 俯视平面，自动隐藏反射板和楼座。Esc 返回 |

厅内净宽 16 米，纵深 24 米，高约 9.4 米。池座两区各 11 排，每排 8 席。后楼座 19 席，左右楼座各 26 席，共 247 席。前排参考点为 (0, 1, -10)，面向 +Z，楼座为 (0, 5.62, -20.38)。播放允许穿行座排和道具来比较声场。楼座听音范围限于后楼座。空间编辑仍可自由飞行。

这是原创厅体，未复刻指定场馆。模型本身不会启动额外音源。按 Esc 开启 [Aurelia 动态声场](aurelia-acoustics.md) 后，声学计算使用厅体尺寸和简化的有限反射面，移动音源或切换座位会更新反射方向和延时。关闭后恢复原有布局的 Wwise 发送。

## 跨设备复现

`Assets/Aurelia.hallmap` 由 `Assets/Editor/HallMapImporter*.cs` 在导入期生成网格和材质。修改生成器后在 Unity 对该资源执行 Reimport。世界坐标以米为单位，厅体根节点保持原点，材质和听音边界使用同一坐标。无需外部模型、纹理包或运行时建模。

在仓库根目录执行以下命令。测试使用本机音库，图像检查需要图形设备。命令里的 Editor 路径可按设备调整。

```powershell
unity test WwiseUpmix --mode EditMode --filter HallPresetSmoke --editor-path D:/Unity/2022.3.62f3c1/Editor/Unity.exe --timeout 300 --output WwiseUpmix/Logs/hall-tests.xml -- -nographics -wwiseEnableWithNoGraphics
unity run WwiseUpmix -e D:/Unity/2022.3.62f3c1/Editor/Unity.exe --timeout 180 --log-file WwiseUpmix/Logs/hall-map.log --no-tail -- -executeMethod HallPreview.Render
```

查看 `WwiseUpmix/Logs/` 下的 listener、balcony、gallery、stage、piano、seats 和 plan 七张 JPG。前两张保留球体，其余隐藏标记。离屏渲染不含 IMGUI。日志中搜索 `HALL_STATS` 获取 1920 × 1080、4× MSAA 下的相机渲染数据。每组连续渲染 16 次后同步读取一个像素，预热两组，再统计 11 组单次均值的中位数和第 90 百分位。此数据不包含完整游戏循环和音频，也不能直接换算成播放器帧率。

## 2026-12-12 本机对比

使用 RTX 4060 Laptop GPU，基准为 `52ebfeb`。表中每个机位均采用相同相机参数，单位为毫秒。

| 机位 | 基准中位数 | 优化后中位数 | 基准 P90 | 优化后 P90 |
| --- | ---: | ---: | ---: | ---: |
| 前排听音位 | 1.528 | 0.981 | 1.550 | 1.158 |
| 楼座前缘全景 | 1.031 | 0.698 | 1.059 | 0.718 |
| 舞台回望 | 0.931 | 0.620 | 0.986 | 0.649 |

圆角曲面共用顶点和连续法线。每排池座按观察距离选择两套共享网格之一。全部网格去重后由 290,400 个顶点降到 139,472 个，存储三角面由 120,756 增至 122,524。计入重复座排后，视锥剔除前按远近级别合计 138,204 至 193,820 个三角面。实际绘制量还取决于视角和 Unity 的 LOD Bias。

木纹和舞台软阴影在导入时生成。移动钢琴和谱架时请修改生成器内的位置并重新导入，否则烘焙阴影不会跟随。灯晕采用一次深度测试的附加绘制，反射使用近似计算。地面、墙面、座区和灯具的光照针对这一座厅体配置。更改厅体尺寸时也需要调整着色器的光照范围。

Unity 的 HallPresetSmoke 测试覆盖地图加载、初始听音位、俯视与标记恢复、Wwise 路由和布局回读。无图形批测中 Wwise 记录了音频线程挂起，需要在目标硬件另做连续播放听音验收。
