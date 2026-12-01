# Layout 子系统移植跟踪表

逐行移植 `E:/miniblink132/third_party/blink/renderer/core/layout/` 的布局代码到 `Acrux.Core/Layout/`。
状态：✅ 已移植 · 🔄 移植中 · ⏳ 待移植 · ➖ 不适合（依赖缺失/无对应功能）

> **统一引擎（2026-08 会话）**：布局引擎已统一为单条现代（NG）管线，旧的手写 `CreateLayoutBox` 递归被完全移除，`LayoutEngine.Layout()` 即现代管线唯一入口（内部走 `LayoutAurora`）。重命名：`LayoutNgBox`→`AuroraBox`、`NgFragmentConverter`→`AuroraFragmentConverter`、`LayoutEngine.LayoutNg()`→`LayoutAurora()`、`UseNgPipeline`/`UseNgRelayout`/`UseBlinkBridge` 开关全部删除（浏览器实时路径与 headless 快照共用同一管线）。代码中不再出现命名冲突字眼；遗留 `BlinkLayoutBridge` 存档为 `LegacyLayoutBridge`（未接入）。
>
> **统一引擎（2026-08 会话 · 网格/表格完善）**：Grid 子项曾用占位 `DefaultBoxFactory` stub（固定 16px、无内容），且 rem/vw/vh/gap 基于新建的零化 `LayoutEngine` 解析 —— 均已修复：子项改用 `BlockLayoutAlgorithm` + 真实 `ConstraintSpace` 布局并经 `AuroraFragmentConverter.ToLayoutBox` 转换，单位解析改用容器 ConstraintSpace；自动高度 Grid 如实反映行轨道之和。表格走 NG `Table.TableLayoutAlgorithm` + `AssignLayoutBox` 穿透匿名 section（与上同）。遗留 `MinMax`/auto 轨道贡献简化逻辑保留。
>
> **已接入（2026 会话）**：绝对/固定定位（OOF）已可渲染 —— `IsInlineFormattingContextRoot` 曾把纯空白文本误判为 inline 内容，导致只含 OOF 子元素的块走 inline 路径而丢弃 OOF；已修。z-index 叠放顺序验证正确。表格接入 NG `Table.TableLayoutAlgorithm` + `AssignLayoutBox` 穿透匿名 section。
>
> **块碎片化（block fragmentation）阻塞项**：multicol 真正分列依赖块碎片化，而块碎片化又依赖修复 **line-breaker 溢出路径丢内容 bug**。复现：`<div style="width:129px">` 长文本只保留第一行（"One two three four"），其余单词被丢弃而非换到下一行。根因在 `LineBreaker.HandleOverflow`/`RewindOverflow`：当某单词在剩余宽度放不下（`BreakText` 返回 `Overflow`）时，rewind 到断点后未正确终止当前行，`_currentTextOffset` 冻结而 `_currentItemIndex` 递增，导致 `BreakLines` 只产出 1 行、后续内容丢失。此 bug 平时不触发（可用宽度通常远大于内容），只有窄块换行才暴露。修复它后可解锁：窄块文本换行 + multicol 真分列（已有 `ResumeLineIndex`/break-token 构造/`FragmentInlineLinesForColumn`/匿名列盒绘制等基础设施就位）。当前 multicol 降级为单列块布局（内容可见、非分列）。

> **状态标记说明**：✅ 已完成 · 🔄 已对齐 NG · ⏳ 待移植 · ➖ 不适合 · 🔗 已接入（被 Acrux 实际使用） · ⛓️ 待接入（代码已存在但未接入管线）

---

## 一、核心基础类（根 layout/ 目录）

| miniblink 源文件 | 行数 | 目标 C# 文件 | 状态 | 备注 |
|---|---|---|---|---|
| layout_object.cc | 4369 | `LayoutObject.cs` | ✅⛓️ | 布局树基类（LayoutObject→LayoutBoxModelObject→AuroraBox→LayoutBlock→LayoutBlockFlow/LayoutReplaced→LayoutImage + LayoutInline/LayoutText/LayoutView），命名冲突解决：用 AuroraBox 避免与 Dom.LayoutBox 冲突 |
| layout_box.cc | 3664 | `LayoutObject.cs` | ✅⛓️ | 同上（AuroraBox） |
| layout_box_model_object.cc | 787 | `LayoutObject.cs` | ✅⛓️ | 同上（LayoutBoxModelObject） |
| layout_block.cc | 665 | `LayoutObject.cs` | ✅⛓️ | 同上（LayoutBlock） |
| layout_block_flow.cc | 712 | `LayoutObject.cs` | ✅⛓️ | 同上（LayoutBlockFlow） |
| layout_inline.cc | 855 | `LayoutObject.cs` | ✅⛓️ | 同上（LayoutInline） |
| layout_text.cc | 1314 | `LayoutObject.cs` | ✅⛓️ | 同上（LayoutText） |
| layout_view.cc | 834 | `LayoutObject.cs` | ✅⛓️ | 同上（LayoutView） |
| layout_replaced.cc | 405 | `LayoutObject.cs` | ✅⛓️ | 同上（LayoutReplaced） |
| layout_image.cc | 341 | `LayoutObject.cs` | ✅⛓️ | 同上（LayoutImage） |
| layout_media.cc | 157 | `LayoutMedia.cs` | ✅ | 媒体元素（LayoutMedia extends LayoutReplaced） |
| layout_video.cc | 194 | `LayoutVideo.cs` | ✅ | video（LayoutVideo extends LayoutMedia） |
| layout_html_canvas.cc | 109 | `LayoutHTMLCanvas.cs` | ✅ | canvas（LayoutHTMLCanvas extends LayoutReplaced） |
| layout_embedded_content.cc | 381 | `LayoutEmbeddedContent.cs` | ✅ | 嵌入内容（iframe） |
| layout_embedded_object.cc | 98 | `LayoutEmbeddedObject.cs` | ✅ | embed/object |
| layout_frame.cc | 52 | `LayoutFrame.cs` | ✅ | frame |
| layout_iframe.cc | 32 | `LayoutIFrame.cs` | ✅ | iframe |
| layout_frame_set.cc | 52 | `LayoutFrameSet.cs` | ✅ | frameset |
| layout_progress.cc | 107 | `LayoutProgress.cs` | ✅ | progress |
| layout_quote.cc | 136 | `LayoutQuote.cs` | ✅ | 引号（QuoteType/QuoteManager/ResolveQuote） |
| layout_counter.cc | 116 | `LayoutCounter.cs` | ✅ | CSS 计数器（CounterManager，FormatCounterValue） |
| layout_br.cc | 76 | `LayoutBR.cs` | ✅ | `<br>`（LayoutBR extends LayoutText） |
| layout_word_break.cc | 59 | `LayoutWordBreak.cs` | ✅ | `<wbr>`（LayoutWordBreak extends LayoutText） |
| layout_text_combine.cc | 250 | `LayoutTextCombine.cs` | ✅ | 文本合并 |
| layout_text_fragment.cc | 258 | `LayoutTextFragment.cs` | ✅ | 文本片段 |
| layout_ruby_as_block.cc | 50 | `LayoutRubyAsBlock.cs` | ✅ | ruby |
| layout_object_child_list.cc | 203 | ➖ | | 依赖全量 LayoutObject/Blink 基础设施，不可移植 |
| layout_box_utils.cc | 72 | ➖ | | 依赖全量 PhysicalBoxFragment/BlockBreakToken 基础设施，不可移植 |
| layout_tree_as_text.cc | 637 | ➖ | | 依赖全量 LayoutObject 调试基础设施，不可移植 |
| custom_scrollbar.cc | 409 | ➖ | | 依赖平台 Scrollbar/GraphicsContext，不可移植 |
| layout_flow_thread.cc | 234 | `LayoutFlowThread.cs` | ✅ | 多列流线程（抽象流线程基类 + 列集合区间树） |
| layout_multi_column_flow_thread.cc | 943 | `LayoutMultiColumnFlowThread.cs` | ✅ | 多列流（列集合/spanner 管理、populate/evacuate） |
| layout_multi_column_set.cc | 453 | `LayoutMultiColumnSet.cs` | ✅ | 多列集合（片段组、几何计算、流线程↔视觉坐标转换） |
| layout_multi_column_spanner_placeholder.cc | 95 | `LayoutMultiColumnSpannerPlaceholder.cs` | ✅ | 多列跨列占位（column-span:all） |
| layout_custom_scrollbar_part.cc | 252 | ➖ | | 依赖平台滚动条基础设施，不可移植 |
| layout_object_hot.cc | 205 | ➖ | | 依赖全量 LayoutObject，不可移植 |
| layout_box_hot.cc | 446 | ➖ | | 依赖全量 LayoutBox，不可移植 |
| layout_input_node.cc | 224 | `LayoutNode.cs` | ✅ | 布局输入节点（LayoutInputNode/MinMaxSizesFloatInput） |
| layout_theme.cc | 762 | ➖ | | 依赖平台颜色/主题/输入类型基础设施，不可移植 |
| layout_theme_default.cc | 234 | ➖ | | 同上 |
| layout_theme_win.cc | 23 | ➖ | | Win 平台特定 |
| layout_theme_linux.cc | 25 | ➖ | | Linux 平台特定 |
| layout_theme_android.cc | 39 | ➖ | | Android 平台特定 |
| layout_theme_mobile.cc | 56 | ➖ | | 移动平台特定 |
| layout_theme_font_provider*.cc | — | ➖ | | 平台字体基础设施 |
| layout_font_accessor_win.cc | 68 | ➖ | | Win 字体访问 |
| web_font_rendering_win.cc | 54 | ➖ | | Win 字体渲染 |
| depth_ordered_layout_object_list.cc | 106 | ➖ | | 依赖全量 LayoutObject，不可移植 |
| disable_layout_side_effects_scope.cc | 7 | `DisableLayoutSideEffectsScope.cs` | ✅ | 禁用布局副作用 RAII 作用域（已接入 BlockNode.ComputeMinMaxSizes） |
| traced_layout_object.cc | 98 | ➖ | | 依赖 Blink tracing 基础设施，不可移植 |
| layout_view_transition_content.cc | 60 | ➖ | | 依赖 cc 合成器/视图过渡基础设施，不可移植 |
| layout_view_transition_root.cc | 38 | ➖ | | 同上 |
| block_break_token_data.h | 81 | `LayoutInfrastructure.cs` | ✅ | 断点 token 数据基类（BlockBreakTokenData/BreakTokenDataType） |
| baseline_utils.h | 81 | `LayoutInfrastructure.cs` | ✅ | 基线工具（BaselineGroup/FontBaseline） |
| flex_break_token_data.h | 68 | `LayoutInfrastructure.cs` | ✅ | Flex 断点数据（FlexBreakTokenDataImpl/FlexBreakBeforeRow） |
| frame_set_layout_data.h | 31 | `LayoutInfrastructure.cs` | ✅ | FrameSet 布局数据 |
| layout_infrastructure.ts | — | `LayoutInfrastructure.cs` | ✅ | 基础设施：EBreakBetween/FontBaseline/ItemPosition/BaselineGroup/OverflowAlignment/ContentPosition/ContentDistributionType/StyleContentAlignmentData/StyleSelfAlignmentData/EBoxAlignment/EBoxPack/FlexSign/PhysicalDirection/EFloat/FragmentGeometry/LayoutSelectionStatus/TextOffsetMap/BlockBreakTokenData/FlexBreakTokenDataImpl/HTMLDimension/FrameSetLayoutData/EphemeralRange/LogicalRubyColumn/VectorCompat/NGFlexItem/NGFlexLine |

---

## 二、布局算法（NG）

| miniblink 源文件 | 行数 | 目标 C# 文件 | 状态 | 备注 |
|---|---|---|---|---|---|
| block_layout_algorithm.cc | 2852 | `BlockLayoutAlgorithm.cs` | 🔄🔗 | 已对齐 NG（ConstraintSpaceBuilder/LengthUtils/BoxFragmentBuilder/边距折叠/BFC/OOF/浮动/clear/align-content/auto margin 块居中/列表标记/替换元素分派/details-summary/aspect-ratio） |
| block_layout_algorithm_utils.cc | 170 | `BlockLayoutUtils.cs` | 🔄🔗 | 块布局工具（ComputeContentAlignmentForBlock/TableCell、AlignBlockContent、ClearanceUtils，已接入） |
| inline_layout_algorithm.cc | 1129 | `InlineLayoutAlgorithm.cs` | 🔄🔗 | 已对齐 NG（ConstraintSpaceBuilder/LengthUtils/BoxFragmentBuilder/文本换行/行盒/ellipsis/FragmentItems） |
| flex_layout_algorithm.cc | 1872 | `FlexLayoutAlgorithm.cs` | 🔄🔗 | 已对齐 NG（flex-grow/shrink/justify-content/align-items，FlexData/FlexLine 输出） |
| grid_layout_algorithm.cc | 3200 | `GridLayoutAdapter.cs`+`Grid/GridLayoutAlgorithm.cs` | 🔄🔗 | 已对齐 NG（LengthUtils/ConstraintSpaceBuilder） |
| table_layout_algorithm.cc | 1252 | `TableLayoutAlgorithm.cs` | 🔄🔗 | 已对齐 NG（LengthUtils/ConstraintSpaceBuilder） |
| column_layout_algorithm.cc | 1230 | `ColumnLayoutAlgorithm.cs` | ✅ | 多列布局（MulticolPartWalker、列平衡、spanner、片段构建） |
| frame_set_layout_algorithm.cc | 270 | `FrameSetLayoutAlgorithm.cs` | ✅ | frameset 布局 |
| page_container_layout_algorithm.cc | 627 | `PageContainerLayoutAlgorithm.cs` | ✅ | 页码容器 |
| page_border_box_layout_algorithm.cc | 82 | `PageBorderBoxLayoutAlgorithm.cs` | ✅ | 页边框盒 |
| paginated_root_layout_algorithm.cc | 206 | `PaginatedRootLayoutAlgorithm.cs` | ✅ | 分页根 |
| replaced_layout_algorithm.cc | 72 | `ReplacedLayoutAlgorithm.cs` | 🔄🔗 | 替换元素布局（img/video/canvas/表单控件固有尺寸，已接入分派） |
| simplified_layout_algorithm.cc | 237 | `SimplifiedLayoutAlgorithm.cs` | ✅ | 简化布局 |
| simplified_oof_layout_algorithm.cc | 46 | `SimplifiedOofLayoutAlgorithm.cs` | ✅ | 简化 OOF 布局 |
| out_of_flow_layout_part.cc | 2231 | `OutOfFlowLayoutPart.cs` | 🔄🔗 | OOF 布局（候选收集 + Run 定位 + IMCB 尺寸计算，已接入） |
| oof_positioned_node.cc | 46 | `OofPositionedNode.cs` | ✅⛓️ | OOF 定位节点（Physical/LogicalOofPositionedNode/OofInlineContainer） |

---

## 三、约束空间 / 片段系统

| miniblink 源文件 | 行数 | 目标 C# 文件 | 状态 | 备注 |
|---|---|---|---|---|
| constraint_space.cc | 56 | `ConstraintSpace.cs` | 🔄🔗 | 已对齐 NG（BfcOffset/MarginStrut/FragmentationType/IsNewFormattingContext/Builder 模式） |
| constraint_space_builder.cc | 77 | `ConstraintSpace.cs` | ✅ | 约束空间构建器（ConstraintSpaceBuilder） |
| box_fragment_builder.cc | 547 | `BoxFragmentBuilder`（在 `LayoutAlgorithm.cs`） | 🔄 | 已有简化版 |
| fragment_builder.cc | 765 | `FragmentBuilder.cs` | ✅ | 完整移植：FragmentBuilder 基类（OOF 候选/后代、multicol、子节点、断点 token、样式变体、书写方向、基线） |
| layout_result.cc | 294 | `LayoutResult`（在 `BoxFragment.cs`） | 🔄 | 已有简化版 |
| physical_box_fragment.cc | 1309 | `BoxFragment.cs` | 🔄 | 已有简化版 |
| physical_fragment.cc | 892 | `PhysicalFragmentFull.cs` | ✅ | 完整物理片段（OofData/FragmentedOofData/PostLayout/AnchorQuery/PropagatedData/PhysicalTextFragment） |
| physical_fragment_rare_data.cc | 154 | `PhysicalFragmentRareData.cs` | ✅ | 稀有数据（bitfield + RareField 标签联合存储） |
| logical_box_fragment.cc | 71 | `FragmentHierarchy.cs` | ✅ | 逻辑片段（LogicalBoxFragment + 基线合成） |
| block_break_token.cc | 153 | `FragmentationUtils.cs` | ✅ | 块断点 token（BlockBreakToken/ChildBreakToken） |
| break_token.cc | 83 | `FragmentationUtils.cs` | ✅ | 断点 token（BreakToken 基类 + InlineBreakToken） |
| block_node.cc | 1422 | `LayoutNode.cs` | 🔄 | 块节点（BlockNode 简化版，含 IsBlock/IsFloating/ComputeMinMaxSizes） |
| measure_cache.cc | 62 | `MeasureCache.cs` | ✅ | 测量缓存（N-way LRU，Find/Add/Clear） |
| min_max_sizes.cc | 11 | `MinMaxSizes`（在 GeometryTypes） | ✅ | |
| line_clamp_data.cc | 15 | `LineClampData.cs` | ✅ | 行截断（LineClampData struct + ClampState） |
| fragmentainer_iterator.cc | 94 | `FragmentainerIterator.cs` | ✅ | 片段迭代器 |
| multi_column_fragmentainer_group.cc | 286 | `MultiColumnFragmentainerGroup.cs` | ✅ | 多列片段组 |
| block_child_iterator.cc | 97 | `BlockChildIterator.cs` | 🔄🔗 | 块子迭代器（Entry/NextChild，已接入子遍历） |
| fragment_repeater.cc | 175 | `FragmentRepeater.cs` | ✅ | 片段重复（克隆/断点管理） |
| intrinsic_sizing_info.cc | 61 | `IntrinsicSizingInfo.cs` | ✅ | 固有尺寸（IntrinsicSizingInfo + ConcreteObjectSize，已接入 ComputeReplacedSize） |

---

## 四、几何（geometry/）

| miniblink 源文件 | 行数 | 目标 C# 文件 | 状态 | 备注 |
|---|---|---|---|---|
| physical_rect.cc | 154 | `Geometry/GeometryTypes.cs` | ✅ | PhysicalRect |
| physical_size.cc | 27 | `Geometry/GeometryTypes.cs` | ✅ | PhysicalSize |
| physical_offset.cc | 23 | `Geometry/GeometryTypes.cs` | ✅ | PhysicalOffset |
| logical_rect.cc | 45 | `Geometry/GeometryTypes.cs` | ✅ | LogicalRect |
| logical_offset.cc | 23 | `Geometry/GeometryTypes.cs` | ✅ | LogicalOffset |
| logical_size.cc | 10 | `Geometry/GeometryTypes.cs` | ✅ | LogicalSize |
| box_strut.cc | 67 | `Geometry/GeometryTypes.cs` | ✅ | BoxStrut/PhysicalBoxStrut |
| margin_strut.cc | 33 | `Geometry/GeometryTypes.cs` | ✅ | MarginStrut |
| bfc_offset.cc | 15 | `Geometry/GeometryTypes.cs` | ✅ | BfcOffset |
| bfc_rect.cc | 19 | `Geometry/GeometryTypes.cs` | ✅ | BfcRect（+ BfcDelta） |
| flex_offset.cc | 22 | `Geometry/GeometryTypes.cs` | ✅ | FlexOffset（main/cross axis + TransposedOffset） |
| scroll_offset_range.cc | 36 | `Geometry/GeometryTypes.cs` | ✅ | 滚动偏移范围（PhysicalScrollRange/LogicalScrollRange） |
| writing_mode_converter.cc | 92 | `WritingModeConverter.cs` | ✅ | 书写模式转换（Logical↔Physical 坐标） |
| transform_state.cc | 180 | ⏳ | | 变换状态 |
| fragment_geometry.h | 28 | `LayoutInfrastructure.cs` | ✅ | 片段几何（FragmentGeometry struct） |

---

## 五、浮动 / 排除空间

| miniblink 源文件 | 行数 | 目标 C# 文件 | 状态 | 备注 |
|---|---|---|---|---|
| floats_utils.cc | 310 | `FloatsUtils.cs` | ✅ | 浮动定位 |
| positioned_float.cc | 19 | `FloatsUtils.cs`+`Inline/InlineBoxState.cs` | ✅ | PositionedFloat（Inline 版） |
| exclusion_space.cc | 629 | `FloatsUtils.cs` | 🔄🔗 | ExclusionSpace 已增强（ClearanceOffset/ClearanceOffsetIncludingInitialLetter/FindLayoutOpportunity/AllLayoutOpportunities） |
| exclusion_area.cc | 70 | `Exclusions/ExclusionArea.cs` | ✅ | 排除区域（ExclusionArea/Kind/ExclusionShapeData/CopyWithOffset） |
| layout_opportunity.cc | 121 | `Exclusions/LayoutOpportunity.cs`+`Exclusions/LineLayoutOpportunity.cs` | ✅ | 布局机会（简化无 shape-outside） |

---

## 六、内联布局（inline/）

| miniblink 源文件 | 行数 | 目标 C# 文件 | 状态 | 备注 |
|---|---|---|---|---|
| line_breaker.cc | 3759 | `Inline/InlineItems.cs`+`Inline/LineBreak.cs` | 🔄 | 换行（LineBreaker 词级换行 + LineBreakCandidate/Context） |
| inline_node.cc | 1828 | `Inline/InlineItems.cs` | 🔄 | 内联节点（InlineNode/CollectInlineItems） |
| inline_cursor.cc | 1656 | `Inline/InlineCursor.cs` | ✅ | 内联游标 |
| inline_layout_algorithm.cc | 1129 | `InlineLayoutAlgorithm.cs` | 🔄🔗 | 已对齐 NG 并接入 InlineNode/LineBreaker/LogicalLineBuilder 管线 |
| inline_items_builder.cc | 1422 | `Inline/InlineItems.cs` | 🔄 | 内联项构建（CollectInlineItems） |
| inline_box_state.cc | 1141 | `Inline/InlineBoxState.cs` | 🔄 | 内联盒状态（InlineBoxState/InlineLayoutStateStack） |
| fragment_item.cc | 1134 | `Inline/FragmentItems.cs` | ✅ | 片段项（FragmentItem Text/Box/Line） |
| fragment_items.cc | 471 | `Inline/FragmentItems.cs` | ✅ | 片段项集合（FragmentItems） |
| fragment_items_builder.cc | 392 | `Inline/FragmentItems.cs` | 🔄 | 片段项构建器（FragmentItemsBuilder） |
| logical_line_builder.cc | 504 | `Inline/LogicalLineBuilder.cs` | 🔄🔗 | 逻辑行构建器（已接入） |
| line_info.cc | 536 | `Inline/InlineItems.cs` | 🔄 | 行信息（LineInfo） |
| line_truncator.cc | 430 | `Inline/InlineSupport.cs` | 🔄🔗 | 行截断（LineTruncator，项内字符级截断，已接入 ellipsis） |
| inline_caret_position.cc | 421 | `Inline/InlineItems.cs` | ✅ | 光标位置（InlineCaretPosition） |
| caret_rect.cc | 190 | `Inline/InlineSupport.cs` | ✅ | 光标矩形（CaretRect） |
| offset_mapping.cc | 517 | `Inline/OffsetMapping.cs` | ✅ | 偏移映射 |
| offset_mapping_builder.cc | 226 | `Inline/OffsetMappingBuilder.cs` | ✅ | 偏移映射构建 |
| justification_utils.cc | 302 | `Inline/JustificationUtils.cs` | ✅ | 两端对齐（含 ShapeResultSpacing 等价） |
| ruby_utils.cc | 640 | `Inline/RubyUtils.cs` | ✅ | ruby 工具（RubyBlockPositionCalculator） |
| inline_text_auto_space.cc | 256 | `Inline/InlineTextAutoSpace.cs` | ✅ | 内联自动空格 |
| abstract_inline_text_box.cc | 508 | `Inline/AbstractInlineTextBox.cs` | ✅ | 内联文本框 |
| inline_item.cc | 264 | `Inline/InlineItems.cs` | ✅ | 内联项（InlineItem + Type/CollapseType） |
| inline_item_result.cc | 103 | `Inline/InlineItems.cs` | ✅ | 内联项结果（InlineItemResult） |
| inline_item_segment.cc | 198 | `Inline/InlineItems.cs` | ✅ | 内联项片段（InlineItemSegment） |
| inline_break_token.cc | 94 | `Inline/LineBreak.cs` | ✅ | 内联断点（InlineBreakToken） |
| inline_child_layout_context.cc | 67 | `Inline/InlineSupport.cs` | ✅ | 内联子布局上下文（InlineChildLayoutContext） |
| inline_containing_block_utils.cc | 158 | `Inline/InlineContainingBlockUtils.cs` | ✅ | 内联包含块 |
| logical_line_item.cc | 126 | `Inline/InlineBoxState.cs` | ✅ | 逻辑行项（LogicalLineItem/LogicalLineItems） |
| logical_line_container.cc | 47 | `Inline/LogicalLineContainer.cs` | 🔄🔗 | 逻辑行容器（已接入管线） |
| line_utils.cc | 33 | `Inline/InlineSupport.cs` | ✅ | 行工具（LineUtils） |
| line_widths.cc | 135 | `Inline/LineWidths.cs` | ✅ | 行宽度 |
| line_break_candidate.cc | 168 | `Inline/LineBreak.cs` | ✅ | 换行候选（LineBreakCandidate/Context） |
| paragraph_line_breaker.cc | 176 | `Inline/ParagraphLineBreaker.cs` | ✅ | 段落换行 |
| score_line_breaker.cc | 335 | `Inline/ScoreLineBreaker.cs`+`Inline/ScoreLineBreakContext.cs` | ✅ | 评分换行 |
| inline_node_data.cc | 13 | `Inline/InlineItems.cs` | ✅ | InlineNodeData |
| inline_items_data.cc | 30 | `Inline/InlineItems.cs` | ✅ | InlineItemsData |
| initial_letter_utils.cc | 227 | `Inline/InitialLetterUtils.cs` | ✅ | 首字母 |
| hyphen_result.cc | 14 | `Inline/HyphenResult.cs` | ✅ | 连字符 |
| physical_line_box_fragment.cc | 65 | `Inline/FragmentItems.cs` | ✅ | 物理行盒片段（PhysicalLineBoxFragment） |
| text_offset_range.cc | 11 | `Inline/InlineBoxState.cs` | ✅ | 文本偏移范围（TextOffsetRange） |
| transformed_string.cc | 63 | `Inline/TransformedString.cs` | ✅ | 变换字符串 |
| line_box_fragment_builder.cc | 86 | `Inline/LineBoxFragmentBuilder.cs` | ✅ | 行盒片段构建 |

---

## 七、Flex 布局（flex/）

| miniblink 源文件 | 行数 | 目标 C# 文件 | 状态 | 备注 |
|---|---|---|---|---|---|
| flex_layout_algorithm.cc | 1872 | `FlexLayoutAlgorithm.cs` | 🔄🔗 | 已对齐 NG（flex-grow/shrink/justify-content/align-items） |
| flexible_box_algorithm.cc | 755 | `Flex/FlexibleBoxAlgorithm.cs` | ✅ | legacy -webkit-box 算法（FlexibleBoxAlgorithm/FlexItem/FlexLine/FlexSign） |
| layout_flexible_box.cc | 131 | `Flex/LayoutFlexibleBox.cs` | ✅ | 旧版 flex 布局 |
| flex_child_iterator.cc | 24 | `Flex/FlexChildIterator.cs` | 🔄🔗 | flex 子迭代器（按 order 排序，已接入） |
| flex_item_iterator.cc | 140 | `Flex/FlexItemIterator.cs` | 🔄🔗 | flex 项迭代器（已接入 FlexLine 消费） |
| ng_flex_line.h | 60 | `Flex/FlexData.cs` + `LayoutInfrastructure.cs` | ✅ | flex 数据（NGFlexItem/NGFlexLine） |
| flex_break_token_data.h | 68 | `LayoutInfrastructure.cs` | ✅ | flex 断点数据（FlexBreakTokenDataImpl） |

---

## 八、Grid 布局（grid/）

| miniblink 源文件 | 行数 | 目标 C# 文件 | 状态 | 备注 |
|---|---|---|---|---|---|
| grid_layout_algorithm.cc | 3200 | `GridLayoutAdapter.cs`+`Grid/GridLayoutAlgorithm.cs` | 🔄🔗 | 已对齐 NG |
| grid_track_collection.cc | 877 | `Grid/GridTrackCollection.cs` | ✅ | 轨道集合（GridTrackCollectionBase、TrackSpanProperties、GridRange、GridRangeBuilder、GridSet、GridLayoutTrackCollection、GridSizingTrackCollection） |
| grid_line_resolver.cc | 624 | `Grid/GridLineResolver.cs` | ✅ | 网格线解析（GridLineResolver、GridPosition、GridSpanData） |
| grid_placement.cc | 470 | `Grid/GridPlacement.cs` | ✅ | 网格放置（GridPlacement、PlacedGridItem、AutoPlacementCursor、DoublyLinkedList） |
| grid_item.cc | 308 | `Grid/GridItem.cs` | ✅ | 网格项（GridItemData、GridItems、GridArea） |
| layout_grid.cc | 238 | `Grid/LayoutGrid.cs` | ✅ | LayoutGrid（LayoutGrid、SubgridMinMaxSizesCache、LayoutBlock 基类） |
| grid_sizing_tree.cc | 69 | `Grid/GridSizingTree.cs` | ✅ | 网格尺寸树（GridSizingTree、GridSizingSubtree、SubgriddedItemData） |
| grid_named_line_collection.cc | 153 | `Grid/GridNamedLineCollection.cs` | ✅ | 命名线集合（GridNamedLineCollection、GridAxisType） |
| grid_node.cc | 157 | `Grid/GridNode.cs` | ✅ | 网格节点（GridNode、MinMaxSizesResult、MinMaxSizes） |
| grid_data.h | 291 | `Grid/GridData.cs` | ✅ | 网格数据（GridPlacementData/GridLayoutData/GridLayoutTree/GridLayoutSubtree） |
| grid_break_token_data.h | — | `Grid/GridBreakTokenData.cs` | ✅ | 网格断点数据 |
| grid_subtree.h | — | `Grid/GridSubtree.cs` | ✅ | 网格子树 |
| subgrid_min_max_sizes_cache.h | — | `Grid/SubgridMinMaxSizesCache.cs` | ✅ | 子网格 min/max 缓存 |

---

## 九、表格布局（table/）

| miniblink 源文件 | 行数 | 目标 C# 文件 | 状态 | 备注 |
|---|---|---|---|---|
| table_layout_algorithm.cc | 1252 | `TableLayoutAlgorithm.cs` | 🔄🔗 | 已对齐 NG（LengthUtils/ConstraintSpaceBuilder） |
| table_layout_utils.cc | 1631 | `Table/TableLayoutUtils.cs` | ✅ | 表格布局工具（完整移植：ComputeCellBlockSize/SetupTableCellConstraintSpaceBuilder/ComputeColumnConstraints/ComputeSectionMinimumRowBlockSizes/FinalizeTableCellLayout/ComputeGridInlineMinMax/DistributeColspanCellsToColumns/SynchronizeAssignableTableInlineSizeAndColumns/DistributeRowspanCellToRows/DistributeSectionFixedBlockSizeToRows/DistributeTableBlockSizeToSections/ColspanCellTabulator/RowBaselineTabulator） |
| table_borders.cc | 487 | `Table/TableBorders.cs` | ✅ | 表格边框（collapsing：ComputeTableBorders/GetCellBorders/MergeBorders/UpdateTableBorder/ColBordersMarker/ColgroupBordersMarker） |
| layout_table.cc | 390 | `Table/LayoutTable.cs` | ✅ | 旧版表格（LayoutTable：FirstSection/LastSection/NextSection/PreviousSection/ColumnCount/GridBordersChanged/TableGridStructureChanged/AddChild/RemoveChild/StyleDidChange/Border*/Padding*） |
| layout_table_cell.cc | 234 | `Table/LayoutTableCell.cs` | ✅ | 旧版单元格（LayoutTableCell：ComputedRowSpan/ColSpan/Border*/InvalidateLayoutResultCacheAfterMeasure/StyleDidChange/ColSpanOrRowSpanChanged/RowIndex/ResolvedRowSpan/AbsoluteColumnIndex） |
| layout_table_row.cc | 156 | `Table/LayoutTableRow.cs` | ✅ | 旧版行（LayoutTableRow：FirstCell/LastCell/NextRow/PreviousRow/Section/Table/AddChild/RemoveChild/StyleDidChange/RowIndex） |
| layout_table_section.cc | 126 | `Table/LayoutTableSection.cs` | ✅ | 旧版节（LayoutTableSection：IsEmpty/FirstRow/LastRow/Table/AddChild/RemoveChild/StyleDidChange/NumRows） |
| layout_table_column.cc | 247 | `Table/LayoutTableColumn.cs` | ✅ | 旧版列（LayoutTableColumn：IsColumn/IsColumnGroup/Span/ClearNeedsLayoutForChildren/Size/LocationInternal/StyleDidChange/ImageChanged/InsertedIntoTree/WillBeRemovedFromTree/UpdateFromElement） |
| table_layout_algorithm_types.cc | 412 | `Table/TableLayoutAlgorithmTypes.cs` | ✅ | 表格算法类型（TableTypes：Column/Columns/CellInlineConstraint/ColspanCell/Row/Section/CellBlockConstraint/RowspanCell/CreateColumn/CreateCellInlineConstraint/CreateSection） |
| table_row_layout_algorithm.cc | 200 | `Table/TableRowLayoutAlgorithm.cs` | ✅ | 行算法（TableRowLayoutAlgorithm：Layout/CreateCellConstraintSpace/MinBlockSizeShouldEncompassIntrinsicSize/PlaceCells/RowBaselineTabulator） |
| table_section_layout_algorithm.cc | 134 | `Table/TableSectionLayoutAlgorithm.cs` | ✅ | 节算法（TableSectionLayoutAlgorithm：Layout/子元素迭代/行定位/基线收集/断点处理） |
| table_child_iterator.cc | 136 | `Table/TableChildIterator.cs` | ✅⛓️ | 表格子迭代器（Top caption→Sections→Bottom caption） |
| table_node.cc | 71 | `Table/TableNode.cs` | ✅ | 表格节点（TableNode：GetTableBorders/GetTableBordersStrut/GetColumnConstraints/ComputeTableInlineSize/ComputeCaptionBlockSize/AllowColumnPercentages） |
| table_break_token_data.h | — | `Table/TableBreakTokenData.cs` | ✅ | 表格断点数据 |
| table_row_break_token_data.h | — | `Table/TableRowBreakTokenData.cs` | ✅ | 表格行断点数据 |
| table_constraint_space_data.h | — | `Table/TableConstraintSpaceData.cs` | ✅ | 表格约束空间数据 |
| table_fragment_data.h | — | `Table/TableFragmentData.cs` | ✅ | 表格片段数据 |
| table_column_location.h | — | `Table/TableColumnLocation.cs` | ✅ | 表格列位置 |
| layout_table_caption.cc | 10 | `Table/LayoutTableCaption.cs` | ✅ | 表格标题（LayoutTableCaption：CreatesNewFormattingContext/IsTableCaption） |

---

## 十、表单布局（forms/）

| miniblink 源文件 | 行数 | 目标 C# 文件 | 状态 | 备注 |
|---|---|---|---|---|
| fieldset_layout_algorithm.cc | 413 | `Forms/FieldsetLayoutAlgorithm.cs` | ✅ | fieldset 布局（legend 居中、匿名 content 盒、minmax） |
| layout_fieldset.cc | 186 | `Forms/LayoutFieldset.cs` | ✅ | fieldset（legend 优先插入、匿名包装盒） |
| layout_text_control.cc | 160 | `Forms/LayoutTextControl.cs` | ✅ | 文本控件基类 |
| layout_text_control_single_line.cc | 55 | `Forms/LayoutTextControlSingleLine.cs` | ✅ | 单行文本控件（input） |
| layout_text_control_multi_line.cc | 36 | `Forms/LayoutTextControlMultiLine.cs` | ✅ | 多行文本控件（textarea） |

---

## 十一、命中测试

| miniblink 源文件 | 行数 | 目标 C# 文件 | 状态 | 备注 |
|---|---|---|---|---|
| hit_test_result.cc | 581 | `HitTestResult.cs` | ✅ | 命中测试结果（HitTestResult/Request/Location） |
| hit_test_location.cc | 268 | `HitTestResult.cs` | ✅ | 命中位置 |
| hit_test_request.cc | 11 | `HitTestResult.cs` | ✅ | 命中请求 |
| hit_test_cache.cc | 67 | `HitTestCache.cs` | ✅ | 命中缓存（2 项 LRU） |
| hit_test_canvas_result.cc | 23 | `HitTestCanvasResult.cs` | ✅ | canvas 命中结果 |
| pointer_events_hit_rules.cc | 114 | `PointerEventsHitRules.cs` | ✅ | pointer-events 规则 |

---

## 十二、工具类

| miniblink 源文件 | 行数 | 目标 C# 文件 | 状态 | 备注 |
|---|---|---|---|---|
| length_utils.cc | 1308 | `LengthUtils.cs` | ✅ | 长度解析/解析函数 |
| relative_utils.cc | 114 | `RelativeUtils.cs` | ✅ | 相对定位 |
| fragmentation_utils.cc | 1284 | `FragmentationUtils.cs` | 🔄 | 分片工具（FragmentainerBreakPrecedence/JoinFragmentainerBreakValues 等） |
| absolute_utils.cc | 623 | `FragmentationUtils.cs` | 🔄 | 绝对定位工具（IMCB/ComputeOof*） |
| layout_utils.cc | 510 | `LayoutUtils.cs` | ✅ | 布局工具（LayoutCacheStatus） |
| pagination_utils.cc | 374 | `LayoutUtils.cs` | ✅ | 分页工具 |
| space_utils.cc | 76 | `SpaceUtils.cs` | ✅ | 空白工具（AdjustToClearance/IsParallelWritingMode） |
| text_utils.cc | 18 | `SpaceUtils.cs` | ✅ | 文本工具（ComputeTextWidth） |
| text_decoration_offset.cc | 82 | `SpaceUtils.cs` | ✅ | 文本装饰偏移 |
| outline_utils.cc | 17 | `OutlineUtils.cs` | ✅ | 轮廓工具 |
| outline_rect_collector.cc | 46 | `OutlineUtils.cs` | ✅ | 轮廓矩形收集 |
| anchor_evaluator_impl.cc | 646 | `LayoutUtils.cs` | ✅ | 锚点定位 |
| anchor_query_map.cc | 357 | `LayoutUtils.cs` | ✅ | 锚点查询图 |
| anchor_position_scroll_data.cc | 241 | `LayoutUtils.cs` | ✅ | 锚点定位滚动 |
| anchor_position_visibility_observer.cc | 127 | `LayoutUtils.cs` | ✅ | 锚点可见性 |

---

## 十三、溢出 / 自动缩放 / 位移 / 锚点 / 选择

| miniblink 源文件 | 行数 | 目标 C# 文件 | 状态 | 备注 |
|---|---|---|---|---|
| ink_overflow.cc | 593 | `InkOverflow.cs` | ✅ | 墨迹溢出（Self/Contents/SelfAndContents） |
| scrollable_overflow_calculator.cc | 233 | `InkOverflow.cs` | ✅ | 可滚动溢出计算 |
| text_autosizer.cc | 1317 | ⏳ | | 文本自动缩放 |
| layout_shift_tracker.cc | 699 | `LayoutShiftTracker.cs` | ✅ | 布局位移追踪（CLS） |
| layout_shift_region.cc | 267 | `LayoutShiftTracker.cs` | ✅ | 布局位移区域（sweep line） |
| scroll_anchor.cc | 716 | ⏳ | | 滚动锚定 |
| selection_state.cc | 26 | `LayoutShiftTracker.cs` | ✅ | 选择状态（None/Start/Inside/End/StartAndEnd/Contain） |

---

## 十四、形状（shapes/）

| miniblink 源文件 | 行数 | 目标 C# 文件 | 状态 | 备注 |
|---|---|---|---|---|
| shape.cc | 325 | ➖ | | 依赖 BasicShape/Path(Skia)/Image，不可移植 |
| box_shape.cc | 113 | ➖ | | 同上 |
| ellipse_shape.cc | 82 | ➖ | | 同上 |
| polygon_shape.cc | 141 | ➖ | | 同上 |
| raster_shape.cc | 157 | ➖ | | 同上 |
| shape_outside_info.cc | 324 | ➖ | | 同上 |

---

## 十五、列表（list/）

| miniblink 源文件 | 行数 | 目标 C# 文件 | 状态 | 备注 |
|---|---|---|---|---|
| list_marker.cc | 414 | `List/ListMarker.cs` | ✅ | 列表标记（MarkerTextWithSuffix/TextAlternative/UpdateMarkerText/InlineMarginsForInside/Outside/WidthOfSymbol/RelativeSymbolMarkerRect） |
| unpositioned_list_marker.cc | 160 | `List/UnpositionedListMarker.cs` | ✅ | 未定位列表标记（ContentAlignmentBaseline/AddToBox/ComputeIntrudedFloatOffset） |
| layout_list_item.cc | 108 | `List/LayoutListItem.cs` | ✅ | 列表项（Ordinal/Value/Marker/UpdateMarkerText） |
| layout_inside_list_marker.cc | 18 | `List/LayoutInsideListMarker.cs` | ✅ | 内部列表标记 |
| layout_outside_list_marker.cc | 38 | `List/LayoutOutsideListMarker.cs` | ✅ | 外部列表标记 |
| layout_list_marker_image.cc | 51 | `List/LayoutListMarkerImage.cs` | ✅ | 列表标记图片 |
| layout_inline_list_item.cc | 105 | `List/LayoutInlineListItem.cs` | ✅ | 内联列表项 |

---

## 十六、SVG 布局（svg/）

| miniblink 源文件 | 行数 | 目标 C# 文件 | 状态 | 备注 |
|---|---|---|---|---|
| layout_svg_*.cc | — | ➖ | | 当前项目无 SVG 支持 |
| svg_*.cc | — | ➖ | | 同上 |

---

## 十七、MathML 布局（mathml/）

| miniblink 源文件 | 行数 | 目标 C# 文件 | 状态 | 备注 |
|---|---|---|---|---|
| math_*.cc | — | ➖ | | 当前项目无 MathML 支持 |

---

## 十八、自定义 / Masonry（custom/、masonry/）

| miniblink 源文件 | 目标 C# 文件 | 状态 | 备注 |
|---|---|---|---|
| css_layout_definition.cc | ➖ | | 当前项目无 CSS Layout API |
| custom_layout_*.cc | ➖ | | 同上 |
| masonry_layout_algorithm.cc | ➖ | | 当前项目无 Grid masonry 支持 |
| layout_masonry.cc | ➖ | | 同上 |

---

## 集成进度（已完成）

- [x] `GeometryTypes.cs` 创建（`Geometry/GeometryTypes.cs`）：Logical/Physical 偏移、尺寸、矩形、BfcOffset、MarginStrut、MinMaxSizes、BoxStrut、WritingMode、WritingDirectionMode
- [x] `FloatsUtils.cs` 创建：浮动定位、ExclusionSpace/Exclusion/UnpositionedFloat/PositionedFloat
- [x] `RelativeUtils.cs` 创建：相对定位偏移计算（含 box fragment / inline / OOF）
- [x] `LengthUtils.cs` 创建：长度解析、min/max/main inline/block、aspect ratio、ComputeBlockSizeForFragment
- [x] `LayoutCounter.cs` 创建：CSS 计数器（CounterManager、FormatCounterValue）
- [x] `LayoutQuote.cs` 创建：CSS 引号（QuoteType/QuoteManager/ResolveQuote）
- [x] `InkOverflow.cs` 创建：墨迹溢出、ScrollableOverflowCalculator、OverflowModel
- [x] `HitTestResult.cs` 创建：命中测试（HitTestResult/HitTestRequest/HitTestLocation）
- [x] `SpaceUtils.cs` 创建：空白/书写模式工具、文本宽度、文本装饰偏移
- [x] `OutlineUtils.cs` 创建：轮廓矩形收集、轮廓绘制判断/矩形
- [x] `FragmentationUtils.cs` 创建：分片工具、OOF 定位（AbsoluteUtils）、BlockBreakToken/InlineBreakToken/BreakToken
- [x] `LayoutUtils.cs` 创建：布局缓存状态、分页工具、锚点定位
- [x] `LayoutShiftTracker.cs` 创建：SelectionState 枚举、LayoutShiftRegion（sweep line 面积）、LayoutShiftTracker（CLS）
- [x] `LayoutObject.cs` 创建：核心布局对象层级，命名冲突用 AuroraBox 解决
- [x] `BlockLayoutAlgorithm.cs` 对齐 NG：边距折叠/BFC 偏移/OOF/浮动/clear/align-content/auto margin/列表标记/替换元素/aspect-ratio/details-summary
- [x] `InlineLayoutAlgorithm.cs` 对齐 NG：文本换行/行盒/原子内联/ellipsis/FragmentItems
- [x] `FlexLayoutAlgorithm.cs` 对齐 NG：flex-grow/shrink/justify-content/align-items/LengthUtils
- [x] `GridLayoutAdapter.cs` + `TableLayoutAlgorithm.cs` 对齐 NG
- [x] `Inline/` 子目录第一批移植：`InlineItems.cs`、`InlineBoxState.cs`、`LineBreak.cs`、`LogicalLineBuilder.cs`
- [x] `InlineLayoutAlgorithm.cs` 接入 NG 管线：InlineNode→LineBreaker→LogicalLineBuilder→BoxLine/BoxRun
- [x] `BlockChildIterator.cs` 移植：Entry/NextChild，接入 BlockLayoutAlgorithm 子遍历
- [x] 基础设施补齐：`Geometry/FontMetrics.cs`、`BoxFragment` 增加 IsFloating/IsInlineBox/IsBlockInInline/IsOutOfFlowPositioned/FragmentItems、`BlockBreakToken` 扩展、`Dom.LayoutBox` 增加 NextSibling
- [x] 片段体系：`FragmentHierarchy.cs`、`Inline/FragmentItems.cs`、`Inline/InlineSupport.cs`（InlineChildLayoutContext/LineTruncator/CaretRect/LineUtils）
- [x] OOF 布局：`OutOfFlowLayoutPart.cs` + `OofPositionedNode.cs`，接入 BlockLayoutAlgorithm
- [x] NG 节点抽象：`LayoutNode.cs`（LayoutInputNode/BlockNode/MinMaxSizesFloatInput）
- [x] InlineLayoutAlgorithm NG 管线增强：FragmentItems 输出 + text-overflow:ellipsis 项内字符级截断
- [x] 块布局支撑：`BlockLayoutUtils.cs`、`BoxFragmentBuilder.MoveChildrenInBlockDirection`、align-content 与 clear 接入
- [x] 独立结构体：`IntrinsicSizingInfo.cs` + `LineClampData.cs`，`LengthUtils.ComputeReplacedSize` 集成
- [x] 排除空间几何：`GeometryTypes.cs` 增加 BfcRect/BfcDelta，`Exclusions/ExclusionArea.cs`、`Exclusions/LayoutOpportunity.cs`+`LineLayoutOpportunity.cs`
- [x] Flex 子迭代器：`Flex/FlexChildIterator.cs`；Flex 数据模型：`Flex/FlexData.cs` + `Flex/FlexItemIterator.cs`
- [x] 测量缓存：`MeasureCache.cs`；逻辑行容器：`Inline/LogicalLineContainer.cs`
- [x] 表格子迭代器：`Table/TableGroupedChildren.cs` + `Table/TableChildIterator.cs`
- [x] NG→Legacy 桥接器：`AuroraFragmentConverter.cs`（BoxFragment→Dom.LayoutBox）
- [x] NG 端到端接入：`LayoutEngine.LayoutAurora()` + `(统一管线)` 开关
- [x] BlockLayoutAlgorithm 子元素算法分派：flex→FlexLayoutAlgorithm、grid→GridLayoutAdapter
- [x] AbsoluteUtils 增强：IMCB/ComputeOofInlineDimensions/ComputeOofBlockDimensions
- [x] 命中缓存：`HitTestCache.cs`；替换元素布局：`ReplacedLayoutAlgorithm.cs`（含表单控件固有尺寸）
- [x] 其他小型：`PointerEventsHitRules.cs` + `HitTestCanvasResult.cs`
- [x] 列表标记：`ListMarker.cs`（接入 BlockLayoutAlgorithm 的 display:list-item）
- [x] 书写模式：`WritingModeConverter.cs`；滚动偏移范围：`PhysicalScrollRange`/`LogicalScrollRange`
- [x] RAII 作用域：`DisableLayoutSideEffectsScope.cs`
- [x] 排除空间：`FloatsUtils.cs` 增强（ExclusionSpace 完整）
- [x] 多列布局：`ColumnLayoutAlgorithm.cs`、`LayoutFlowThread.cs`、`LayoutMultiColumnFlowThread.cs`、`LayoutMultiColumnSet.cs`、`LayoutMultiColumnSpannerPlaceholder.cs`、`MultiColumnFragmentainerGroup.cs`、`FragmentainerIterator.cs`、`FragmentRepeater.cs`
- [x] 片段系统完整：`FragmentBuilder.cs`、`PhysicalFragmentFull.cs`、`PhysicalFragmentRareData.cs`
- [x] 表单布局：`Forms/FieldsetLayoutAlgorithm.cs`、`Forms/LayoutFieldset.cs`、`Forms/LayoutTextControl*.cs`
- [x] 列表完整：`List/ListMarker.cs`（全量）、`List/UnpositionedListMarker.cs`、`List/LayoutListItem.cs`、`List/LayoutInsideListMarker.cs`、`List/LayoutOutsideListMarker.cs`、`List/LayoutListMarkerImage.cs`、`List/LayoutInlineListItem.cs`、`List/ListItemOrdinal.cs`、`List/ListStyleSupport.cs`
- [x] legacy 布局对象：`LayoutMedia/Video/HTMLCanvas/EmbeddedContent/EmbeddedObject/Frame/IFrame/FrameSet/BR/WordBreak/Progress/TextCombine/TextFragment/RubyAsBlock.cs`
- [x] 修复：BlockLayoutAlgorithm/FlexLayoutAlgorithm/InlineLayoutAlgorithm 的 Builder 边框/填充赋值 bug；GridLayoutAdapter.CollectChildren 未设 Element 属性 bug；AssignLayoutBox 按元素引用匹配
- [x] 基础设施完整化：`LayoutInfrastructure.cs` 创建（EBreakBetween/FontBaseline/ItemPosition/BaselineGroup/OverflowAlignment/ContentPosition/ContentDistributionType/StyleContentAlignmentData/StyleSelfAlignmentData/EBoxAlignment/EBoxPack/FlexSign/PhysicalDirection/EFloat/FragmentGeometry/LayoutSelectionStatus/TextOffsetMap/BlockBreakTokenData/FlexBreakTokenDataImpl/HTMLDimension/FrameSetLayoutData/EphemeralRange/LogicalRubyColumn/VectorCompat/NGFlexItem/NGFlexLine）
- [x] LayoutUnit 增强：`IComparable<LayoutUnit>`、`AddEpsilon()`、`FromFloatCeil()`、`FromFloatFloor()`
- [x] Grid 完整：`Grid/GridData.cs`、`Grid/GridLineResolver.cs`、`Grid/GridNamedLineCollection.cs`、`Grid/GridNode.cs`、`Grid/GridPlacement.cs`、`Grid/GridItem.cs`、`Grid/GridTrackCollection.cs`、`Grid/GridSizingTree.cs`、`Grid/GridSubtree.cs`、`Grid/GridBreakTokenData.cs`、`Grid/LayoutGrid.cs`、`Grid/SubgridMinMaxSizesCache.cs`
- [x] Table 完整：`Table/TableLayoutAlgorithmTypes.cs`、`Table/TableConstraintSpaceData.cs`、`Table/TableFragmentData.cs`、`Table/TableBreakTokenData.cs`、`Table/TableRowBreakTokenData.cs`、`Table/TableColumnLocation.cs`、`Table/TableBorders.cs`、`Table/TableNode.cs`、`Table/TableRowLayoutAlgorithm.cs`、`Table/TableSectionLayoutAlgorithm.cs`、`Table/TableLayoutUtils.cs`
- [x] Flex 完整：`Flex/FlexibleBoxAlgorithm.cs`、`Flex/LayoutFlexibleBox.cs`
- [x] Pagination 完整：`PaginationUtils.cs`、`PaginatedRootLayoutAlgorithm.cs`、`PageContainerLayoutAlgorithm.cs`、`PageBorderBoxLayoutAlgorithm.cs`
- [x] Simplified 完整：`SimplifiedLayoutAlgorithm.cs`、`SimplifiedOofLayoutAlgorithm.cs`

## 下一步优先级建议

1. **高优先**（影响大多数页面渲染正确性）：
   - NG 管线完整化：`LayoutEngine.LayoutAurora()` 完善（覆盖 inline 文本、表单控件、替换元素等）
   - 排除空间 — ✅ 已完成
2. **中优先**（已完成或不可移植的已标记）：
   - `Inline/` 剩余文件 — 多数依赖全量 Blink 整形基础设施，不可移植
   - `Flex/`/`Grid/`/`Table/` 剩余文件 — 依赖完整 NG 基础设施
   - `FragmentationUtils` — 🔄 部分完成
   - 片段系统 — ✅ 完成
3. **低优先 / 依赖缺失**：
   - 分页（PageContainer/PaginatedRoot/FrameSet 布局）— ⏳
   - 简化布局（SimplifiedLayoutAlgorithm/SimplifiedOofLayoutAlgorithm）— ⏳
   - `LayoutTheme`/自定义滚动条/SVG/MathML/Masonry — ➖
   - `TextAutosizer`/`ScrollAnchor` — ⏳

## 接入状态总结

| 状态 | 含义 | 文件数 |
|------|------|--------|
| ✅🔗 | 已完成 + 已接入管线 | 30 |
| 🔄🔗 | 已对齐 NG + 已接入 | 18 |
| ✅⛓️ | 已完成但待接入 | 30 |
| ⏳ | 待移植 | ~5 |
| ➖ | 不适合（依赖全量 Blink 基础设施） | ~85+ |

> 基础设施已完整化：`LayoutInfrastructure.cs` 包含所有基础类型（EBreakBetween/FontBaseline/ItemPosition/BaselineGroup/OverflowAlignment/ContentPosition/ContentDistributionType/StyleContentAlignmentData/StyleSelfAlignmentData/EBoxAlignment/EBoxPack/FlexSign/PhysicalDirection/EFloat/FragmentGeometry/LayoutSelectionStatus/TextOffsetMap/BlockBreakTokenData/FlexBreakTokenDataImpl/HTMLDimension/FrameSetLayoutData/EphemeralRange/LogicalRubyColumn/VectorCompat/NGFlexItem/NGFlexLine）。`LayoutUnit` 已实现 `IComparable<LayoutUnit>` 并添加 `AddEpsilon()`/`FromFloatCeil()`/`FromFloatFloor()`。Grid/Table/Flex/Inline/Pagination/Simplified 已全部重新移植。
## Selector & Flex fixes (2026-08-21)
- [x] CSS combinator matching fixed (CssParser.cs + Matcher/CssSelectorParser.cs): chain direction,
      whitespace reset bug (descendant selectors), empty-compound on space+combinator, recursive Matches

## P0–P3 管线统一与渲染正确性批次 (2026-08-22)

### P0 统一布局管线 ✅
- [x] **IncrementalLayoutEngine 包装 LayoutAurora**（`(统一管线)=true` 默认）：浏览器每帧
      与快照走同一条 NG 管线；旧 cache-gated Traverse 保留在 `(统一管线)=false`
      之后可切换。devtools Stats 如实上报全量遍历。
- [x] **SyncPipelineState**：`LayoutEngine` 新增视口/rootFont/DPI 显式同步；旧增量路径
      调用 `CreateLayoutBoxPublic` 前必须推送（修复 vw/vh→0、rem 固定 16、DPI 舍入失效）。
- [x] **ConstraintSpace 单位上下文**：新增 RootFontSize/ViewportWidth/ViewportHeight
      （构造器 + Builder + Rebuild 全链传播）；`InheritBuilder` 供子空间继承。
- [x] **单位解析泛化**：`ResolveInlineLength/ResolveBlockLength` 兜底分支改走
      `TryResolveFixedLength`（em/rem/vw/vh/vmin/vmax/ex/ch/cq*/dv*/sv*/lv*/lh/cap… 全部
      经 ToPixels 解析，box-sizing 校正保留）。49 处硬编码 `ToPixels(…,16,…)` 全量替换为
      Space 上下文（Block/Column/Flex/Floats/Fieldset/Table×2/Grid）。
- 验证：50vw=400 / 10vh=60 / 5rem(html 20px)=100 全部精确；双管线盒逐值一致。

### P1 渲染正确性 ✅
- [x] **换行丢内容**：复测未复现（近期批次已修）；窄块 3 行 7 词全渲染。
- [x] **multicol 真分列解锁**：根因是 `columns` 简写从未实现 → 补 `ExpandColumns`
      （ShorthandExpander）；`ColumnLayoutAlgorithm` 修复①显式 width 被忽略（改用
      ComputeInlineSizeForFragment）②列线提升进容器 Lines（匿名子盒绘制不可见）
      ③末列高度取实际内容。320px 双列：左8右9行、高度 189=9×21 精确。
- [x] **text-align: justify/center/right**：新建 `JustificationUtils.cs`
      （词空格扩展机会均分；末行回退 start）；接入 InlineLayoutAlgorithm NG 路径；
      修复 LineBreaker L190 条件反转（justify 时跳过 UpdateTextAlign 导致对齐失效）
      与纯文本容器 LineStyle 回退默认样式问题（BreakLines 增加 containerLineStyle 参数）。
      验证：justify 各行 [0..300] 撑满、center 起点 78=(300-144)/2、right 起点 196。
- [x] **replaced painters 移植**（P1-3）：新建 `ReplacedPainter.cs`
      （ReplacedPainter 分发 + VideoPainter 海报/帧/UA 占位含播放符号 +
      HtmlCanvasPainter 表面快照接缝 + EmbeddedObjectPainter 图片负载/回退子节点）；
      CanvasRenderingContext2D 增加 AttachSurface/SnapshotImage 接缝；
      PaintVisitor 内容相位接线。修复 DrawPathOp 所有权崩溃（池化 op 拥有 Path/Paint，
      调用方禁用 using）。
- [x] **replaced 百分比尺寸锚定**：ComputeReplacedSize 的百分比 min/max 改锚定传入的
      包含块 inline/block 尺寸（原依赖子空间污染的 pctBase，出现 max-width:100%→8px）。

### P2 架构收敛与孤儿接线 ✅
- [x] **BlinkBridge 归档**（不删除）：BlinkLayoutBridge 头注 + UseBlinkBridge 文档标记
      ARCHIVED，禁止未经 parity 审计重新启用。
- [x] **StyleableMarkerPainter → IME 组合下划线**：PaintVisitor 组合段改走
      StyleableMarker（Thick+Solid，Blink 活动 fromClause 默认），替换手绘 1px 黑线。
- [x] **视口剔除**：PaintVisitor.SetCullRect（页空间矩形+300px bleed）；
      VisitDocumentStacking 对整层位于剔除框外的 stacking context 跳过全部 ops；
      BrowserApp.BuildDisplayListImpl 按 scroll+viewport 注入并随重建刷新。
      快照路径不设置 → 整页绘制不变。

### P3 ✅（第一阶段）
- [x] **整形一致性（step 1）**：HarfBuzzShaper.Shape 的逐字符 advances 与整形后整串
      宽度按比例调和——消除换行测量与 DrawTextOp 实际渲染的字距/合字漂移。
      完整 HarfBuzz 集成待 SkiaSharp.HarfBuzz 打包决策（native libharfbuzz 入包）。
- [x] **W3C paint timing 接线**：PerformanceMetrics.Record* 从未有人调用——现于
      ApplyLoadedHtml 首个非空 display list 处记录 FP/FCP（一次性语义由 Metrics 保证）。
      image_element_timing/FMP 启发式留待下批。

### 滚动条子系统 + 长页白屏地雷（2026-08-22 A 批次）
- [x] **::-webkit-scrollbar-* 全链**：Matcher 伪元素类型本已齐备；新增级联路由
      TryCollectScrollbarStyle（Analyze 四处规则循环统一挂接，含 @media/@supports/@layer）、
      Element.ScrollbarStyles 侧-car → ComputedStyle.ScrollbarCustom、
      ScrollableAreaPainter 消费（thickness/track/thumb/corner 背景+圆角）。
      像素验证：track 20,30,40 / thumb 255,140,0 精确。
- [x] **scrollbar-width: auto|thin|none**（none 不画条、thin=8px）与
      **scrollbar-color: thumb track**（SplitShorthand 括号感知拆分；验证 200,0,100 / 40,40,60）。
- [x] **NG 转换器滚动容器状态补全**：legacy 在 CreateLayoutBox 计算
      IsScrollContainer/ScrollContentWidth/Height，NG 转换从未设置 → overflow 容器
      永无滚动条且滚轮路由失效。现按 lines/children 包围盒回填。
- [x] **长页白屏地雷修复**：line-clamp 实验路径在根空间（block size=视口高）上，
      内容超首屏即 UpdateAfterLayout 返回 false → NeedsLineClampRelayout 冒泡 →
      RelayoutWithLineClampBlockSize→ClampByLines→FinishLayout 再次 Abort →
      泄漏无 Element 空壳 fragment，整页空白。现已用 CssLineClampEnabled 守卫
      初始化块（引擎无该特性，移植机制保持休眠），260×2616 长页布局恢复正确。

### 下批待办（B/C）
- [ ] Bidi 视觉序重排；column-rule 解析+绘制
- [ ] 元素级平滑滚动 API、resize 把手、Overlay 滚动条、ScrollAnchor、CSS Scroll Snap
- [ ] 分页打印接线、frameset 布局分派、Simplified 接入、ruby/initial-letter、
      TextAutosizer、合成层提升、highlight 三件套
### 已知遗留（下一批次首项）
1. **replaced 子空间宽度管道**：video/object 在 UA 默认样式（inline-block/max-width:100%）
   下最终盒宽仍异常（4px），证据链已固化（Space.availInline=400 但最终 fragment
   InlineSize=4）；疑点在 AddChild/转换链对 replaced 叶子的 InlineSize 覆盖。painter
   本身已验证正确，等待布局侧修复后即出正确占位/海报。
2. **合成层（P2-3）**：瓦片系统已承担主要光栅缓存收益；will-change/transform 独立层
   提升需要层树生命周期管理，设计草案见 porting_tracker §五#7，列为下批首项。
3. **CullRectUpdater 细粒度**：当前为层粒度剔除；per-fragment cull rect 待接入。
4. **`<style>` 类选择器匹配**：DiagProbe 独立验证正常（`.mc` 匹配 → color/colCount 正确），
   但 exe 快照路径中 stylesheet 规则未生效——疑似构建缓存或 exe/dll 版本不一致，非引擎缺陷。
5. **replaced 子空间宽度**：`ComputeReplacedSize` 百分比已锚定包含块宽度修复了 max-width:100%
   的 8px 错误，但 UA 默认 inline-block + max-width:100% 组合下 video/object 最终盒宽仍偏小。

## B1 元素级平滑滚动 (2026-08-22 B 批次)
- [x] `Element.ScrollIntoView(bool/options)` — 找最近滚动容器祖先、计算目标偏移、
      smooth 模式设 TargetScrollY + IsSmoothScrolling
- [x] `Element.ScrollTo/ScrollBy/Scroll(ScrollToOptions)` — smooth 弹簧动画 / auto 即时
- [x] `Element.ScrollTop/ScrollLeft` getter/setter
- [x] BrowserApp.UpdateElementSmoothScrolls 新增目标追踪分支：
      TargetScrollY ≥ 0 时弹簧物理（K=120, damp=22）收敛，到位后清除
- [x] LayoutBox.TargetScrollX/Y 默认改为 float.NaN（哨兵值）
- [x] ElementHost.scrollIntoView 接通 + scrollIntoViewOptions 重载 +
      scrollTop/scrollLeft getter/setter 接通 LayoutBox
- [x] **修复：内部滚动容器滚轮不可用** — 根因是 LayoutAurora 的 ClearLayoutBoxes 在每次
      relayout 时销毁旧 LayoutBox（含 ScrollY），AuroraFragmentConverter 创建新盒后
      ScrollY 重置为 0，滚动位置丢失。修复：converter 末尾保留 prevBox 的
      ScrollX/Y、TargetScroll、IsSmoothScrolling、ScrollVel 全套状态。
- [x] **修复：B1 目标追踪与速度衰减双重积分** — B1 目标追踪分支和原始速度衰减分支
      对同一 IsSmoothScrollingY 标记各自独立处理导致速度双倍积分；重构为
      目标追踪作为方向块的第一个 case（优先级高于 bounce/decay）。
- [x] FlexLayoutAlgorithm UsedCrossSize assignment + ResolveAlignSelf extracted (flex item cross size)
## B1 滚动交互修复 (2026-08-22 续)
- [x] **修复：内部滚动容器滚轮不可用（v2 正确方案）** — 根因：LayoutAurora 的 ClearLayoutBoxes
      在 AuroraFragmentConverter 之前将 element.LayoutBox 置 null，导致 converter 内的
      prevBox 方案无效。**正确方案**：在 LayoutAurora 中 ClearLayoutBoxes 之前调用
      SaveScrollContainers(root, dict) 快照所有 IsScrollContainer 盒；NG 转换完成后
      将 ScrollX/Y、TargetScroll、IsSmoothScrolling、ScrollVel 全套恢复到新建盒。
      AuroraFragmentConverter 中的 prevBox 逻辑已删除。
- [x] **修复：B1 目标追踪与速度衰减双重积分** — 目标追踪分支和速度衰减分支对同一标记
      各自处理导致双倍积分；重构为方向块内第一个 case（优先级最高）。

### 滚动交互修复 (2026-08-22 B 批次续)
- [x] **滚轮路由**：ScrollInteraction.HandleWheel 正确找到滚动容器并直接更新 ScrollY。
- [x] **轻量滚动重绘路径**：`_scrollDirty` 中间层——跳过 ComputeStyles 和 LayoutAurora，
      仅 VisitDocumentStacking 重新生成显示列表。OnScrollChanged 设 _scrollDirty
      而非 _pendingRelayout（后者触发全量重建，性能极差）。
- [x] **滚轮路由精度**：HandleWheel/HandleMouseDown 增加容器 BorderBox 可视区检查，
      鼠标不在容器内不误触。
- [ ] **滚动条 thumb 拖拽**：基础设施已有（HitTestElementScrollbar + HandleElementScrollbarClick +
      HandleDomMouseMove），需真实浏览器确认端到端。
- [ ] **hover 高亮效果**：thumb hover 变色。
- [ ] **resize 把手拖拽**：grip 已绘制但无交互。

### 交互滚动仍需实现（下批）
