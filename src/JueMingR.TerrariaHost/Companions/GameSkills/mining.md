## 矿点、镐力与实得数量

用 `find_game` 的 kind=observe、operation=observe_tiles 查看现场；kind=tool 可查询 find_world_memory、find_game_items、get_game_item_sources 和 query_inventory。确认图格类型、掉落物、镐力和许可数量。用 `find_game` 的 kind=details 查 mine_area，再用 `start_local_task` 提交。指定范围内全挖用 extent=all 和 mode=break，发话时的位置与证据限定区域。要带回矿石用 mode=collect，只有实际入包才计入收集。

## 放置、敲凿和拆墙

用 `find_game` 的 kind=observe、operation=observe_tiles 复核目标，kind=details 查看 world_use。放置前确认材料、空位与支撑条件。前景、墙、树木和可锤物采用不同动作。用 `start_local_task` 提交，等实际图格变化与用料回执。多步委托在作业后的 steps 保留返回或 stand_by。
