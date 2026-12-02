## 用已记微光池处理手里的东西

先确认玩家指的是哪件物品、数量，以及发话时实际持物。用 `find_game` 的 kind=tool 查询 get_companion_state、query_inventory、find_world_memory 或 read_world_memory，其中 find_world_memory 的 arguments.kind=shimmer。用 kind=details 查询 shimmer_item，再用 `start_local_task` 提交，注明实际物品、数量与现场引用。使用发送时持物的委托保留 held_at_send=true，确认“那个池”的原位置并在投入前重新查水。

## 投入和转化是两个事实

原版微光可能作物品转化、拆回材料或触发特殊效果，也可能因条件不满足而不能处理。现场可以投放且观察到实际产物时，才说转化成功。如果只见背包扣除或物品掉进世界，说明已投入，等待原版或者联机权威结果。池子已干或不能从当前位置安全投入时，不扣物，更新原地点的状态。玩家允许改找别处时，再查其他有可用证据的池子。
