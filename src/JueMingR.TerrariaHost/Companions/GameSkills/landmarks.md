## 按存档找到地标和材料

“我脚下”和“你脚下”均按发话时位置，当前选点按实际选择。用 `find_game` 的 kind=observe、operation=observe_destinations 查标记，kind=tool 可调用 find_world_memory、read_world_memory 和 query_world_materials。现场引用由执行队友重新观察。存地点时先用 kind=observe、operation=observe_tiles，再用 `start_local_task` 的 operation=write_world_memory 提交，更新使用当前修订。未加载区块仍属于未知范围。
