# Paint 子系统移植跟踪表

逐行移植 `E:/miniblink132/third_party/blink/renderer/core/paint/` 的绘制代码到 `Prism/`。
状态：✅ 已移植 · 🔄 移植中 · ⏳ 待移植 · ➖ 不适合（依赖缺失/实验性）

## 核心绘制（高优先级）

| miniblink 源文件 | 行数 | 目标 C# 文件 | 状态 | 备注 |
|---|---|---|---|---|
| `paint_phase.h` | ~90 | `BoxFragmentPainter.cs` (`PaintPhase` 枚举) | ✅ | 完整枚举 + helper |
| `box_fragment_painter.cc` | 2392 | `BoxFragmentPainter.cs` | ✅ | `Paint`/`PaintInternal`/`PaintObject`/`PaintAllPhasesAtomically`/`PaintBlockChildren`/`PaintLineBoxes` |
| `box_painter_base.cc` | 1183 | `BoxPainterBase.cs` | ✅ | `PaintFillLayers`/`PaintFillLayer`/`PaintFillLayerBackground`/`PaintNormalBoxShadow`/`PaintInsetBoxShadow` 系列 |
| `box_background_paint_context.cc` | 327 | `BoxPainterBase.cs` (`BoxBackgroundPaintContext`) | ✅ | 定位区域 / effective clip / offsets |
| `text_fragment_painter.cc` | 485 | `TextFragmentPainter.cs` | ✅ | `PaintSymbol` 列表符号 / disclosure 三角 |
| `rounded_border_geometry.cc` | — | `BoxPainterBase.cs` (`RoundedBorderGeometry`) | ✅ | 圆角边框几何 |
| `box_painter.cc` | — | `BoxFragmentPainter.cs` | ✅ | 仅 `RecordRegionCaptureData`/`RecordScrollHitTestData`（合成层元数据，不适用）；主绘制入口由 `PaintElement` 相位编排覆盖 |
| `paint_layer_painter.cc` | — | ✅ | `PaintLayerPainter.cs` | 层背景/内容/溢出控制绘制；由 `VisitDocumentStacking` 调用替换内联 clip 包裹 |
| `box_border_painter.cc` | — | `BoxBorderPainter.cs` | ✅ | 边框绘制（double/ridge/groove/渐变/透明度分组/斜切 join） |
| `object_painter.cc` | — | `PaintVisitor.DrawElementOutline` + `BoxFragmentPainter.PaintElement` | ✅ | `PaintOutline`→`OutlinePainter`、`PaintAllPhasesAtomically` 相位编排已覆盖；URL 元数据/命中测试为打印·合成层特性，不适用 |
| `outline_painter.cc` | — | `OutlinePainter.cs` | ✅ | 直角轮廓环路径 + 收缩/圆角变换 + 逐边描边 |
| `decoration_line_painter.cc` | — | `TextDecorationPainter.cs` | ✅ | 文本装饰线（厚度/下划线/上划线/删除线/双线/波浪线几何） |
| `text_painter.cc` | — | `DrawTextOp.Execute` | ✅ | 文本绘制核心（阴影/装饰/强调标记已接入；`PaintWithTextShadow` 相位已接入；ink-skip `ClipDecorationsStripe` 已接入：`DrawTextOp.ComputeSkipInkClips` 用 `SKTextBlob.GetIntercepts` 取字形墨迹 x 区间，`TextDecorationPainter.PaintUnderOrOverLines` 按 `Difference` 裁剪 under/over 线；line-through 不 skip-ink） |
| `text_decoration_painter.cc` | — | `TextDecorationPainter.cs` | ✅ | 装饰线相位（under/over 在文字前、line-through 在文字后，各带阴影相位，已接入 `DrawTextOp.Execute`） |
| `text_shadow_painter.cc` | — | `DrawTextOp.Execute` | ✅ | 文本阴影（逐阴影绘制 + blur，已接入） |
| `inline_box_fragment_painter.cc` | — | `InlineBoxFragmentPainter.cs` | ✅ | 内联元素绘制（背景/边框/阴影相位，`HasBoxDecorationBackground` 守卫） |
| `background_image_geometry.cc` | — | `BackgroundImageGeometry.cs` | ✅ | 背景图几何（tile/phase/size） |

## 分层 / 属性树

| miniblink 源文件 | 行数 | 目标 C# 文件 | 状态 | 备注 |
|---|---|---|---|---|
| `paint_layer.cc` | 879 | `PaintLayer.cs` | ✅ | 分层构建/绘制顺序（`VisitDocumentStacking` 已接入主进程与标签页进程） |
| `paint_layer_paint_order_iterator.cc` | — | `PaintLayer.cs` | ✅ | 绘制顺序迭代（`GetPaintOrder`） |
| `paint_property_tree_builder.cc` | 3424 | `PaintPropertyTree.cs` | ✅ | 属性树构建（已存在，参考架构） |
| `pre_paint_tree_walk.cc` | — | ✅ | `PaintPropertyTree.cs` (`PrePaintTreeWalk`) | 已接入 `PaintVisitor.VisitDocumentStacking`，每次绘制前重建 transform/clip/effect/scroll 属性树 |
| `paint_layer_clipper.cc` | — | ✅ | `PaintLayerClipper.cs` | 按 DOM 祖先收集 overflow clip，并包裹 stacking layer 绘制；当前 layer 自身 clip 由 `PaintVisitor` 处理 |
| `scoped_paint_state.cc` | — | ✅ | `ScopedPaintState.cs` | 对象/内容两级状态作用域，保存 paint offset/cull rect，按实际 push 逆序恢复 layer/transform/clip |

## 特殊元素绘制

| miniblink 源文件 | 行数 | 目标 C# 文件 | 状态 | 备注 |
|---|---|---|---|---|
| `frame_painter.cc` | — | ✅ | `FramePainter.cs` | 根/视口 canvas 范围、base color 与传播背景源；body 背景传播时图片资源使用正确源元素 |
| `view_painter.cc` | — | `ViewPainter.cs` + `PaintVisitor.PaintViewBackground` | ✅ | canvas 背景传播（base 色与 html/body 背景 Blend、视口∪文档矩形、BackgroundTransfersToView 跳过元素自身背景） |
| `scrollable_area_painter.cc` | — | ✅ | `ScrollableAreaPainter.cs` | 横/纵 track 与 thumb、双轴 corner、滚动位置 clamp；由 `DrawScrollbar` 接入且在 contents state 外绘制 |
| `image_painter.cc` | — | ✅ | `ImagePainter.cs` | alt 文字回退、width/height 属性、loading=lazy 支持、object-fit 五种模式 |
| `replaced_painter.cc` | — | `ReplacedPainter.cs` | ✅ | 替换元素（IMG/VIDEO/CANVAS/OBJECT/EMBED 分发，已接入 `PaintVisitor`） |
| `table_painters.cc` | — | ✅ | `TablePainter.cs` | 表格背景绘制在 grid rect；table/section/row 背景传播到 cells |
| `fieldset_painter.cc` | — | ✅ | `FieldsetPainter.cs` | 四条边框 + legend 顶部缺口；替代 `PaintVisitor.DrawFieldsetBorder` |
| `embedded_object_painter.cc` | — | `ReplacedPainter.cs` | ✅ | 嵌入对象分支（`ReplacedPainter.Paint` 路由） |
| `html_canvas_painter.cc` | — | `ReplacedPainter.cs` | ✅ | canvas 分支 |
| `video_painter.cc` | — | `ReplacedPainter.cs` | ✅ | video 分支 |
| `theme_painter.cc` | — | ✅ | `ThemePainter.cs` | checkbox/radio/button/textfield/menulist/progress/slider 原生外观 |
| `custom_scrollbar_theme.cc` | — | `CustomScrollbarTheme.cs` | ✅ | 自定义滚动条（Bar/Track/Thumb/Corner 分部绘制，thumb 长度与位置同参考数学；`ScrollableAreaPainter` 在 `ScrollbarCustom.HasAny` 时分派） |

## 装饰 / 高亮

| miniblink 源文件 | 行数 | 目标 C# 文件 | 状态 | 备注 |
|---|---|---|---|---|
| `highlight_painter.cc` | — | ✅ | `HighlightPainter.cs` | ::selection 高亮区域计算与绘制；已接入 `PaintVisitor` 三个文本绘制路径 |
| `highlight_overlay.cc` | — | `HighlightOverlay.cs` | ✅ | 高亮叠加几何（片段合并/换行、selection tint 解析、marker 下划线）；`HighlightPainter.PaintOverlaySelection`/`PaintMarkerDecoration` 接入，简单 selection 快路径不变 |
| `css_mask_painter.cc` | — | ✅ | `MaskPainter.cs` | mask-image 加载与 luminance 遮罩；`PushLayerOp` 支持 `MaskImage` 属性 |
| `clip_path_clipper.cc` | — | ✅ | `ClipPathClipper.cs` | circle/ellipse/inset/polygon/rect 解析；已接入 `PaintVisitor` 替代内联 `ParseClipPath` |
| `filter_effect_builder.cc` | — | `FilterRenderer.cs` | ✅ | 已存在，支持 blur/brightness/contrast/saturate/grayscale/sepia/invert/hue-rotate/opacity/drop-shadow
| `nine_piece_image_painter.cc` | — | ✅ | `NinePieceImagePainter.cs` | 九宫格切片 + 拉伸/重复；已接入 `DrawElementBorder` 和 `InlineBoxFragmentPainter` |
| `nine_piece_image_grid.cc` | — | ✅ | `NinePieceImagePainter.cs` | 九宫格 grid 几何计算 |

## 其他（低优先级 / 不适用）

| miniblink 源文件 | 行数 | 目标 C# 文件 | 状态 | 备注 |
|---|---|---|---|---|
| `*_test.cc` | — | — | ➖ | 测试，项目不运行测试 |
| `svg_*.cc` | — | — | ⏳ | SVG 支持（当前无 SVG） |
| `mathml_painter.cc` | — | — | ⏳ | MathML |
| `url_metadata_utils.cc` | — | `UrlMetadataUtils.cs` | ✅ | 链接 URL 元数据收集（`Collect` 沿 LayoutBox 树按 anchor 聚合文本与范围） |
| `link_highlight_impl.cc` | — | `LinkHighlightImpl.cs` | ✅ | 点击/点按高亮（圆角半透明 flash，`PaintVisitor.PaintLinkHighlight` 可选接入，默认管线不变） |
| `text_combine_painter.cc` | — | ➖ | 垂直文本合并，无对应布局 |
| `paint_controller_paint_test.cc` | — | — | ➖ | 测试 |

## 合成 / 瓦片化（2026-08 批）
| miniblink 源文件 | 行数 | 目标 C# 文件 | 状态 | 备注 |
|---|---|---|---|---|
| `compositing_reason_finder.cc` | — | `CompositingReason.cs` + `CompositingReasonFinder.cs` | ✅ | 纯分类器：`ReasonsFor(style)`（3D transform / will-change / scroll 依赖定位 / blend / filter / mask / clip-path / 动画），仅映射 `ComputedStyle` 可计算谓词，缺失属性跳过而非臆造 |
| `cc/tiles/tile_manager.cc` 等 | — | `TileManager.cs`（Core/Performance/Compositor） | ✅ | 已存在；本轮审计：移除孤立 eviction-candidates 队列（evict 直连字典）、清理失效状态、预算按 tile 数执行（见 TODO(audit)） |
| `cc/raster/*` | — | `TileRasterizer.cs` | ✅ | 审计修复：出队时置 Rasterizing 状态防被淘汰/清预算误释放，`Clear` 清除在途标记；`PredictiveTileScheduler.ClearPending` 支持缓存失效后丢弃陈旧预栅格 |
| `cc/base` 预算 | — | `TiledCompositor.cs`（Rendering） | ✅ | 审计修复：`InvalidateAll` 后清预测调度器；overscan 环未按 picture 边界裁剪，见 `// TODO(audit)`（缺 picture-bounds API） |

- [ ] 瓦片化正确性待办（审计遗留，见 `// TODO(audit)`）：① EnforceMemoryBudget 按字节而非 tile 数（当前统一 tileSize 下 ≈ 等价）；② overscan 环需按 picture 内容边界 clamp，避免画布外透明 tile 浪费。
- [x] **瓦片合成器接入渲染管线**：`SkiaRenderer.RenderWithScroll` 在 `_useTileCompositor` 时走 `TiledCompositor.Render`（否则回退 picture 缓存路径）。`Render` 契约扩展为 `Render(canvas, physicalViewport, physicalScale, originX, originY, displayList)`：内部 `Save → ResetMatrix → Translate(-origin) → ClipRect(physicalViewport)`；`origin = (scrollX*ps, scrollY*ps + contentOffsetY*dpi*(resScale-1))`，`ps = dpi*resScale` 保证瓦片（page 逻辑坐标 → 物理设备像素）与原矩阵语义完全一致；幂等推导已双次验证。`PumpPredictiveTiles` 同步套用同一 origin 变换，坐标自洽。过时调用点 `PerfSmokeTest` 改用 `displayList:` 具名参数。
- [x] **瓦片模式滚动懒加载修复**：滚动后新区域空白数秒 / 部分区域永不渲染。根因：①滚动走 `_scrollDirty` 分支重建 display list → 每次都产生新对象 → `TiledCompositor.Render` 引用不等 → `InvalidateAll()`，瓦片缓存每次滚动全部作废并整体重栅格（空白数秒）；②display list 由视口 cull（±300px bleed）裁剪，cull 外瓦片 `GetOpsInRect` 取不到 op → 栅格成透明并作为有效空瓦片缓存（永不渲染）。修复：`SkiaRenderer.TileCompositorActive` 暴露瓦片管线状态；瓦片激活时 `BuildDisplayListImpl` 跳过 `SetCullRect`（全页 DL，任意距离的瓦片都能懒取到 op），`RenderFrame._scrollDirty` 分支直接跳过重建与失效（滚动仅改 origin，瓦片按页坐标缓存，复用即瞬时）；picture 路径的 cull 与滚动重建保持不变。
- [x] **预测预栅格管线接通（消除快滚 pop-in）**：`_predictedViewport` / `PumpPredictiveTiles` / `SchedulePreRasters` 此前仅 PerfSmokeTest 使用，主程序中无人喂给、无人泵取，滚动只靠 1 圈 overscan（512px）预铺，快滚必然现场同步栅格 → 逐块白屏填充。修复：`SkiaRenderer.ReportScrollVelocity` 把 CSS px/s 速度 ×`physicalScale` 折算为物理像素再喂入调度器（与物理像素视口同构）；`RenderWithScroll` 瓦片分支每帧以 `ComputePredictiveBand`（视口沿速度方向外推 200ms 行程）为预测带，`SetPredictedViewport` + `PumpPredictiveTiles` 在每帧背景栅格预算（`MaxBackgroundTilesPerFrame`=16）内超前铺好行进方向瓦片；静止时 band=viewport 跳过泵取。
- [x] **预测带上限 + 泵取去重（修复滚动卡死回归）**：速度尖峰（小 dt 帧）→ 200ms 外推行程可达数十万像素 → 预测带被放大到上千 tile 行，`PumpPredictiveTiles` 原先每次调用又对带内全部 key 重复 `SchedulePreRasters`（16 次 × `TilesForRect`）→ 单帧上百万次字典操作 → 一滚动即卡死。修复：`ComputePredictiveBand` 把外推距离钳制在 `MaxLookaheadPx`（4096 物理像素 ≈ 8 tile 行）；泵取只调用一次 `SchedulePreRasters`，实际填缓存仍由带内 `DrawOrBuildTile` 循环承担且受 16/帧预算约束。
- [x] **区域失效不再被 DL 引用换入全量抹除（打字/局部重绘优化）**：`Invalidate(rect)`→`InvalidateRect` 后，`Render` 因 DL 引用不等而 `_displayListVersion++`→`InvalidateAll`，把区域失效的收益清零，每次重排版都整体重栅格。修复：`TiledCompositor` 增加 `_regionInvalidatedSinceLastSwap` 标志——`InvalidateRect` 置位、`Render` 换入新 DL 时若标志为否则仅推进版本（区域瓦片已丢、幸存瓦片版本未变直接复用），非区域换入/`SetDisplayList`/`InvalidateAll` 均清除标志保持原安全语义；生产唯一区域失效调用点 `BrowserApp`（未 re-layout 的聚焦表单）满足「失效区外内容一致」契约。
- [x] **瓦片栅格改为「记录一次、逐瓦片回放」**：`EnsurePicture()` 在 display list 变更时把整页 op 记录进一个 `SKPicture`（费钱的重活每页只做一次），`RasterizeTile` 改为 `Clip/Translate/DrawPicture` 回放并顺带算出 op 包围盒 `_pictureBounds`，相交测试跳过画布外瓦片（对应参考 `IntersectsRect` 门控）。
- [x] **滚动帧零栅格化（保留帧合成 + 全瓦片延迟）**：把可见瓦片的帧内内联栅格进一步去掉——那份内联是把整页 `SKPicture` 逐瓦片回放，每帧对新露出条带（2~6 tile）做多次全页回放，直接拖垮滚动帧。修复分三面：
  - (a) `DrawOrBuildTile`：`DeferRasterization` 下**所有瓦片（含可见条带）一律入延迟队列、绝不帧内栅格**；画片边界检查前移（未相交先跳过不入队）；背景 cache-hit 不再向表面 blit（在视口裁剪外纯浪费）。
  - (b) **保留帧合成**：主程序 `RenderFrame` 在「瓦片激活 ∧ 未重排 ∧ (上次帧延迟栅格有残留 ∨ 本帧在滚动 ∨ `_scrollDirty`)」时**跳过页区域 `Canvas.Clear(White)`**——未就绪瓦片处保留上一帧像素（对应参考「retain surface / present 即合成」语义），完成后由 `HasPendingRasterWork` 请求一帧补绘；无残留帧照常清白，输入光标/叠加层仍锐利。帧内栅格完全消失，滚动帧 ≈ 纯合成。
  - (c) **停掉无处消费的 hub 预铺**：生产路径没人泵 `TileRasterizer`（`_raster` 只进不出），`Render`/`PumpPredictiveTiles` 里的 `SchedulePreRasters` 在滚动期把 256px 网格的 band key 无界入队并每 key 做 `_pending.Contains` 全队线性扫描——纯浪费还拖慢帧。移除两处 hub 调度调用，预测带仍由 `ComputePredictiveBand`（取 `_hubPredictor.Velocity`）驱动、带内瓦片经 `DrawOrBuildTile` 入自身 `_deferred`（`_deferredKeys` O(1) 去重）。速度 → 预算选择（滚动 5ms / 静止 20ms）沿用；可见瓦片先入队先排空。
  - 用户实机验证：滚动恢复流畅（"很好，恢复流畅了一些"），但暴露保留帧合成的边缘缺陷：**滚动条列、页面底/右边缘**这些**没有页面内容的视口区域永远没有瓦片覆盖**，缓存像素永久残留 → 出现陈旧条带/瓦片痕迹。
- [x] **修复页边缘/滚动条条带的陈旧像素（视口内无内容区填白）**：保留帧合成只保留「有瓦片」的区域；`_pictureBounds` 之外（短页底部、窄列右侧即滚动条列、负偏移滚动时的上/左）没有任何瓦片也永远不会栅格，陈旧像素永久残留。修复：`TiledCompositor.Render` 每帧在瓦片合成后把**超出 `_pictureBounds` 但仍在物理视口内的四条带**（左/右/上/下）用页面背景白填充（`physicalViewport → page` 换算不过 origin：`physicalViewport` 本就是「页位置×ps」设备坐标，除以 `physicalScale` 即 page 空间）；画完即满足无残留，滚动条随后照常叠加在填充之上。
- [x] **自适应瓦片尺寸（按内容收敛网格）**：`TileSizeCalculator` 的 CPU 栅格规则搬入 `ComputeAdaptiveTileSize`：内容窄于默认 tile 时纵向放大（`defaultH = maxUntiledH`）、内容矮时横向放大（`defaultW = maxUntiledW`）、双维都小于 untiled 尺寸则整页单块；随后按内容 `roundUp64` 收敛、`roundUp4` 对齐、再 clamp 到 `MaxTextureSize`。网格为**均匀瓦片 + 末行/末列按 picture 边界收敛**（对应参考 tiling 的 last-row/last-column clamp）：`CellRect` 取代 `tx*(t+1)*tileSize` 全等瓦片、`CellPixels` 按 cell 算非方栅格尺寸（`EstimatedBytes = w*h*4`）、`DrawImage` 目标点用 `_tileW/_tileH`；`EnsurePicture` 在每次重录后重算网格，`Render`/`PumpPredictiveTiles` 入口先 `EnsurePicture()` 保证一帧内网格单一；`PageXToTile/PageYToTile`、`GetEffectiveTileCap` 同步切换。默认（`AdaptiveTileSize=false`）仍为 512 均匀网格，行为与之前一致。

### 用户反馈三问题的根因与修复（2026-09-05）
- [x] **页面滚动条滚动时整条被叠加变黑**：`ChromeRenderer.RenderScrollbars` 用半透明黑画 track（α=8）与 thumb（α=80），直接叠在未清白的保留表面上——滚动（尤其拖拽）期间的多帧叠加把滚动条列一路累积到黑。修复：绘制前先用**不透明白**给纵向/横向滚动条条带（含角）铺底，半透明轨道与滑块依旧叠加其上；无论走瓦片还是直存 picture 路径、无论是否跳过 `Canvas.Clear`，条带每帧都从干净白底重绘，不再累积。
- [x] **平滑滚动越界后视口外空白区被错误叠加画面**：页面级弹性/动量滚动允许 `scrollY<0` 或 `scrollY+vH>contentHeight`，越界区没有瓦片覆盖（超出 `_pictureBounds`）也没有新的 `Canvas.Clear`，保留表面把上一帧内容残留叠进空白带。修复：瓦片路径 `TiledCompositor.Render` 的填白四条带以**物理视口（页位置×ps 设备坐标）÷physicalScale = page/op 空间视口**判定；越界上带（`Top < pictureBounds.Top`）与越界下带（`Bottom > pictureBounds.Bottom`）由该填充兜底成白；滚动条列在同机制下外侧也有填充（配合上条的滚动条铺底双保险）。
- [x] **内部容器滚动条极卡并整页闪烁**：`UpdateElementSmoothScrolls`/元素滚轮/元素滚动条拖拽每帧 `scrollY` 变化后设 `_pendingRelayout` → 每帧全量 style 计算 + layout + 整页 display list 重建 → DL 引用换入 → `InvalidateAll()` + 全瓦片重栅格（帧内甚至来不及）→ 白闪与卡顿。而绘制本来就在 paint 期读 `box.ScrollY/ScrollX`（`PushTransform(-scroll)` + clip），**元素滚动不需要 relayout**。修复：新增 `_elementScrollDirty` + `MarkElementScrollDirty(box)`（四触发点：滚轮直改、平滑动画、V/X 拖拽），RenderFrame 走**免 style/layout 的纯 paint 重建**（复用 `_scrollDirty` 分支模式），并对滚动容器**op 空间 padding box 做 `InvalidateRect` 区域失效**（`_regionInvalidatedSinceLastSwap` 机制保证 DL 换入不 bump 版本、容器外瓦片存活）——每帧只重栅格滚动盒区域，消除白闪与整页重栅格。
- [x] **元素滚动帧进保留合成 + 录制范围按视口裁剪（第二轮，用户复测仍卡顿/闪烁）**：① 上一轮的 `_elementScrollDirty` 分支虽做了区域失效，但 `tileBacklogRetained` 未含 `_elementScrollDirty` → 元素滚动帧仍 `Canvas.Clear(White)`，被失效的盒子一帧显白 → 高频白闪。修复：保留条件加入 `_elementScrollDirty`，元素滚动帧整帧走保留合成，区域瓦片留一帧滞后平滑跟进。② 元素滚动每帧重建 DL → `EnsurePicture` 把**整页**重录成 `SKPicture`（元素滚动专属的每帧全文档重放）。修复：录制区收紧为「pictureBounds ∪ op 空间视口+一个 tile 余量 ∪ 预测带 ∪ 本帧失效区并集」（`_lastPhysicalViewport/_predictedViewport/_pendingInvalidateUnion`，`InvalidateRect` 累计 union，`Render` 帧首重置）——逐帧重录从 O(整页) 降为 O(可见+变更区)。③ 越界空白带填白用硬编码白，与实际页面传播背景色不一致会有接缝。修复：`PaintVisitor.ViewBackgroundColor` 暴露传播混合后的 canvas 背景色，经 `RenderWithScroll(backgroundFill)` 传入 `TiledCompositor.Render` 作为条带填充色（默认白）。

## 集成进度

- [x] `BoxFragmentPainter` 创建（阶段分发，已接入 `PaintDocument`）
- [x] `BoxPainterBase` 创建（阴影/背景/边框算法库）
- [x] `TextFragmentPainter` 创建（列表符号）
- [x] `OutlinePainter` 创建（直角轮廓环/圆角变换/逐边描边，已接入 `PaintVisitor.DrawElementOutline`）
- [x] `BackgroundImageGeometry` 创建（tile/phase/size 计算）
- [x] `PaintVisitor.DrawElementBackground` 接入 `BoxPainterBase`（外/内阴影走逐行移植算法）
- [x] `PaintVisitor.DrawElementBorder` 接入 `BoxBorderPainter` 移植（圆角/斜切 join/透明度分组/双线等走逐行移植算法）
- [x] 背景图几何接入 `BackgroundImageGeometry`（`DrawBackgroundImage` 已走 Calculate/DrawBackgroundTiles）
- [x] `TextDecorationPainter` 移植并接入 `DrawTextOp`（下划线/上划线/删除线/双线/点线/虚线/波浪线，含像素对齐与基线偏移）
- [x] 强调标记移植并接入 `DrawTextOp`（`text-emphasis` 标记字符映射、over/under 偏移、`CanReceiveTextEmphasis` 字符过滤、逐字符居中绘制；样式解析含 position 长属性与 shorthand 扩展）
- [x] `TextDecorationPainter` 相位重构（`PaintUnderOrOverLines`/`PaintLineThrough` 拆分，under/over 前置、line-through 后置，各带 `PaintWithTextShadow` 阴影相位，`DrawTextOp.Execute` 绘制顺序与 miniblink 快路径一致）
- [x] `ViewPainter` 移植并接入（`ViewPainter.cs` 静态工具：`Blend`/`HasBackground`/`BackgroundTransfersToView`/`BackgroundStyleForCanvas`；`PaintVisitor.PaintViewBackground` 在 `VisitDocument`/`VisitDocumentStacking` 入口绘制 canvas 背景，`int.MinValue` ZIndex 保证沉底；`VisitElement` 依据 `BackgroundTransfersToView` 跳过 html/body 自身背景层）
- [x] `InlineBoxFragmentPainter` 创建并接入（`PaintBackgroundBorderShadow` 相位走移植算法：normal shadow→fill layers→inset shadow→border 顺序、递归 fill-layer 绘制；`PaintVisitor.DrawInlineChildrenDecorations` 用 `HasBoxDecorationBackground` 守卫 + 走新 painter，`DrawElementOutline` 保留；`BoxPainter`/`PaintBackgroundFill` internal 访问器复用共享绘制，内联元素背景图经 `PaintBackgroundFill` 正确渲染）
- [x] `PaintLayer` stacking traversal 接入（无布局盒的表格结构节点继续向下收集/绘制，主窗口与标签页进程统一使用 CSS 层顺序）
- [x] `PaintLayerPainter` 创建并接入（层背景/内容/溢出控制绘制，替代 stacking 遍历中的内联 clip 包裹）
- [x] `ClipPathClipper` 创建并接入（`ClipPathClipper.Parse` 替代 `PaintVisitor.ParseClipPath`，五种形状解析）
- [x] `HighlightPainter` 创建并接入（`HighlightPainter.PaintHighlight` 替代三处内联 selection 绘制）
- [x] `FieldsetPainter` 创建并接入（legend 顶部缺口，替代 `PaintVisitor.DrawFieldsetBorder`）
- [x] `MaskPainter` 创建并接入（`css-mask` 支持，`PushLayerOp` 扩展 `MaskImage`）
- [x] `TablePainter` 创建并接入（表格背景绘制在 grid rect，表格背景传播到 cells）
- [x] `NinePieceImagePainter` 创建并接入（border-image 九宫格切片/拉伸/重复，接入 `DrawElementBorder` 和 `InlineBoxFragmentPainter`）

> 移植原则：算法结构与源文件保持一致；不适用的平台依赖（GraphicsContext/PaintController 等）映射到 `DisplayList` + `PaintOpPool` 基础设施。

- [x] PaintLayer order-property paint sorting (ParticipatesInOrderedLayout + SortByOrder, mirrors
paint_layer_stacking_node.cc GetOrderSortedChildren / OrderLessThan: only siblings participating in a
flex/grid container are stably-reordered by order, out-of-flow items count as order 0, wired into the
neg/auto/pos z-order list collection)
- [x] Fixed all CSS combinator matching in both CssParser.cs ParseSelectorChain and Matcher/CssSelectorParser.cs:
- [x]   - Chain direction reversed (root = rightmost compound, Parent/Next points left) so A>B / A B no
- [x]     longer matched the ancestor tag/class against the child element
- [x]   - Whitespace split branch was missing current reset, so .anc .dec parsed as .anc + .anc.dec
- [x]     and every descendant selector silently failed
- [x]   - > + ~ preceded by whitespace emitted an empty compound; no empty part is now emitted
- [x]   - Matches recurses the whole Parent chain by Combinator (Child/Descendant/AdjacentSibling/GeneralSibling)
- [x] FlexLayoutAlgorithm: UsedCrossSize was never assigned so flex items laid out at zero cross size;
- [x]   default stretch now uses lineCrossSize, definite cross size keeps HypotheticalCrossSize;
- [x]   extracted ResolveAlignSelf helper
## Remaining paint items (2026-08-21, batch)
- [x] LineRelativeRect (line_relative_rect.h/.cc): LineRelativeOffset + LineRelativeRect with float geometry,
      CreateFromLineBox / Create / ComputeRelativeToPhysicalTransform (SKMatrix) / Inflate / Unite /
      EnclosingLineRelativeRect, pixel-snapping helpers; WritingMode enum extended with SidewaysRl/SidewaysLr
- [x] BoxReflection + BoxReflectionUtils (box_reflection_utils.h/.cc): BoxReflection with ReflectionMatrix /
      MapRect; StyleReflection data type added to Core.Dom + ComputedStyle.BoxReflect; ForPaintLayer maps
      direction/offset/mask onto paint ops
- [x] InlinePaintContext (inline_paint_context.h/.cc): DecoratingBox + AppliedTextDecoration (added to
      ComputedStyle.AppliedTextDecorations with identity-cached list) + InlinePaintContext with
      Push/Pop/Clear/SyncDecoratingBox and RAII scopes ScopedInlineItem / ScopedLineBox / ScopedPaintOffset
- [x] PaintLayerStackingNode (paint_layer_stacking_node.h/.cc): PosZOrderList / NegZOrderList,
      Dirty/Update/RebuildZOrderLists via GetOrderSortedChildren + CollectLayers + ZIndexLessThan,
      StyleDidChange; PaintLayer gained public Children enumeration
- [x] FrameSetPainter (frame_set_painter.h/.cc): FrameSetLayoutData filled in Core (Col/RowSizes,
      AllowBorder, BorderThickness, HasBorderColor), painter emits resize-border DrawRectOps following
      the row/column grid with start/end edge color strokes
- [x] StyleableMarkerPainter (styleable_marker_painter.h/.cc): StyleableMarker + ImeTextSpanUnderlineStyle,
      ShouldPaintUnderline + PaintUnderline mapping to stroke rects / squiggle path
      (solid/dash/dot/squiggle, thick/thin thickness, composition markers)
- [x] BoxModelObjectPainter (box_model_object_painter.h/.cc): facade over BoxPainterBase + AdjustRectForScrolledContent
- [x] Display-list bound items (simplified):
      - FragmentData (Core/Paint/FragmentData.cs): PaintOffset / UniqueId / FragmentID / sticky constraints /
        cull rects, property-tree nodes dropped
      - PaintInvalidatorContext + PaintInvalidationSubtreeFlags filled into existing stub (LayoutSupportTypes.cs)
      - CullRectUpdater: layer-tree walk assigning CullRect / ContentsCullRect (no property tree)
      - SelectionBoundsRecorder: records selection bounds to a sink at dispose
- Regression: font-metrics/multicol/narrow/valign/spans2/sizes/table/zindex/borders/btn all pass, 0 build errors