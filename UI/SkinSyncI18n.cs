using System.Collections.Generic;
using UnityEngine;

namespace SkinSyncMod
{
    /// <summary>提供中英文界面文本查询、参数格式化与装备槽位名称本地化。</summary>
    internal static class SkinSyncI18n
    {
        private static readonly string[] ChineseKeywords =
        {
            "中文", "汉化", "简中", "简体", "繁中", "繁体", "繁體", "chinese"
        };

        private static readonly Dictionary<string, string> _zh = new Dictionary<string, string>
        {
            ["app.name"] = "皮肤同步",
            ["app.menu_button"] = "皮肤同步",
            ["bridge.status_by_skinsync"] = "由 SkinSync 提供 · v{0}",
            ["update.notice"] = "SkinSync 有新版本：{0}（点击此处打开下载页）",
            ["tab.settings"] = "设置",
            ["tab.skins"] = "角色",
            ["tab.current"] = "当前角色设置",
            ["tab.about"] = "关于",
            ["status.current_skin"] = "当前皮肤：{0}",
            ["status.no_skin"] = "尚未选择皮肤",

            ["sec.hotkeys"] = "快捷键",
            ["sec.misc"] = "其他",
            ["lbl.ui_scale"] = "缩放:",
            ["lbl.language"] = "界面语言：",
            ["opt.language_auto"] = "跟随游戏",
            ["opt.language_zh"] = "中文",
            ["opt.language_en"] = "English",
            ["sw.show_log_in_console"] = "在游戏控制台显示模组日志",
            ["sw.accept_update_notice"] = "接受新版本更新提示",
            ["sec.visual"] = "视觉",
            ["sw.hide_game_wearables"] = "隐藏游戏装备 sprite（保留装甲 / 保暖等逻辑）",
            ["sw.require_equipment"] = "配件配了 requireWornSlot 时，仅穿戴对应装备 slot 才显示",
            ["sw.render_custom_blood"] = "按皮肤配置渲染自定义血液（关闭可省性能）",
            ["sw.replace_menu_portrait"] = "替换主界面立绘、选角角色图与角色简介（自定义贴图优先）",
            ["sw.auto_gen_menu_portrait"] = "无自定义立绘时按皮肤部件组装主标题 3 帧眨眼角色",
            ["sw.auto_gen_select_portraits"] = "无自定义选角图时按皮肤部件组装 3 槽位角色与匹配白轮廓",
            ["sw.replace_character_dialogue"] = "按皮肤 dialogue.json 替换角色游戏内语音字幕与暂停语录",
            ["sw.replace_wound_view"] = "自定义医疗面板身体剪影、终端面板颜色与面板文字颜色",
            ["sw.auto_gen_wound_body"] = "无自定义身体图时自动生成原版黑白红风格头部与翅膀剪影",
            ["sw.tail_deform"] = "启用尾巴形变（关闭显示原 sprite）",
            ["sw.vanilla_self"] = "只自己使用游戏原版皮肤（不套自定义皮肤）",
            ["sw.vanilla_others"] = "除自己外都用游戏原版皮肤",

            ["sec.sync"] = "多人同步",
            ["sync.no_together_hint"] = "未找到 Together 多人联机模组，多人同步选项不可用",
            ["sync.network_off_hint"] = "尚未进入多人会话，以下设置将在主机 / 客户端连接后生效",
            ["lbl.sync_mode"] = "同步策略：",
            ["sync.mode_on_enter"] = "进入游戏一键同步",
            ["sync.mode_passive"] = "仅被动响应改动",
            ["sw.sync_accessories"] = "同步配件配置（toggle / 偏移 / Z）",
            ["sw.sync_tail"] = "同步尾巴形变参数",

            ["sw.skin_pack_sync"] = "自动同步缺失的他人皮肤包（默认仅存临时会话缓存）",
            ["sw.skin_pack_persist"] = "将接收到的皮肤包永久写入 plugins/CustomSprites/（关闭仅存临时缓存）",
            ["sw.allow_peers_persist"] = "允许对方永久保存我发送的皮肤包（关闭则对方仅存临时缓存）",
            ["lbl.hotkey_toggle_panel"] = "打开 / 关闭面板：",
            ["lbl.hotkey_next_skin"] = "切下一个皮肤：",
            ["lbl.hotkey_prev_skin"] = "切上一个皮肤：",
            ["lbl.hotkey_rescan"] = "重新扫描皮肤：",
            ["btn.unbound"] = "未绑定",
            ["btn.press_a_key"] = "请按下新按键…",
            ["btn.clear"] = "清除",
            ["btn.cancel"] = "取消",

            ["btn.skin_in_use"] = "正在使用",
            ["btn.rescan"] = "重新扫描",
            ["fmt.skins_count"] = "共 {0} 个皮肤",
            ["msg.no_skins"] = "在 plugins/CustomSprites/ 下未找到任何皮肤目录。",
            ["btn.apply_skin"] = "切换到此皮肤",

            ["sec.accessories"] = "配件",
            ["sec.menu_dialogue"] = "主界面立绘与语音字幕",
            ["status.menu_portrait_detected"] = "主界面立绘（Menu/）：已检测到自定义资源（优先使用贴图）",
            ["status.menu_portrait_auto"] = "主界面立绘（Menu/）：未配置自定义贴图（已启用皮肤部件自动组装）",
            ["status.menu_portrait_missing"] = "主界面立绘（Menu/）：未配置（沿用原版）",
            ["status.dialogue_loaded"] = "角色语音字幕（dialogue.json）：已加载 {0} 个台词键，暂停语录组 {1} 项",
            ["status.dialogue_missing"] = "角色语音字幕（dialogue.json）：未配置（沿用原版）",
            ["status.wound_view_loaded"] = "医疗面板（WoundView/）：已加载 {0} 张自定义身体图，终端配色：{1}",
            ["status.wound_view_auto"] = "医疗面板（WoundView/）：身体图 {0}，终端配色：{1}",
            ["status.wound_body_auto"] = "自动生成（原版黑白红剪影）",
            ["status.wound_body_vanilla"] = "沿用原版",
            ["status.wound_view_missing"] = "医疗面板（WoundView/）：未配置（沿用原版）",
            ["status.wound_theme_global"] = "游戏内实时自定义",
            ["status.wound_theme_yes"] = "皮肤配置已启用",
            ["status.wound_theme_no"] = "原版绿",
            ["btn.export_dialogue_template"] = "导出台词模板",
            ["btn.reload_menu_dialogue"] = "重新加载立绘 / 台词 / 医疗",
            ["btn.open_wound_panel_colors"] = "调整医疗面板颜色 →",
            ["msg.dialogue_template_exported"] = "已导出模板到当前皮肤目录：{0}（改名为 dialogue.json 生效）",
            ["msg.dialogue_template_failed"] = "导出模板失败：{0}",
            ["msg.menu_dialogue_reloaded"] = "已重新加载主界面立绘、角色台词与医疗面板配置",
            ["msg.no_accessories"] = "当前皮肤没有配件配置（accessories.json 缺失或为空）。",
            ["msg.no_skin_yet"] = "尚未选择皮肤。请先在角色页切换到一个皮肤。",
            ["sw.on"] = "开",
            ["sw.off"] = "关",

            ["sec.tail"] = "尾巴形变",
            ["lbl.tail_on"] = "[已启用]",
            ["lbl.tail_off"] = "[未启用]",
            ["tail.front_guard"] = "前侧约束（防止飘到正面）",
            ["tail.segments"] = "分段数",
            ["tail.iters"] = "约束迭代次数",
            ["tail.damping"] = "阻尼",
            ["tail.speed_damping"] = "速度阻尼（移动越快阻尼越大）",
            ["tail.stiffness"] = "距离约束强度",
            ["tail.max_bend"] = "最大弯角（度）",
            ["tail.anchor_follow"] = "首节软跟随",
            ["tail.smoothness"] = "平滑度",
            ["tail.max_step"] = "单步最大位移",
            ["tail.max_fixed_dt"] = "子步上限",
            ["tail.front_guard_margin"] = "前侧裕度",
            ["tail.gravity_x"] = "重力 X",
            ["tail.gravity_y"] = "重力 Y",
            ["tail.wind_freq"] = "风频率",
            ["tail.wind_amp"] = "风幅度",
            ["tail.speed_disturb"] = "速度扰动",
            ["tail.reset"] = "重置默认",
            ["tail.confirm_reset"] = "确认重置",

            ["acc.enabled"] = "启用配件",
            ["acc.off_x"] = "X 偏移（像素）",
            ["acc.off_y"] = "Y 偏移（像素）",
            ["acc.rotation"] = "旋转（度）",
            ["acc.z_order"] = "Z 排序",
            ["acc.require_slot"] = "依赖装备：{0}",

            ["slot.arms"] = "臂套",
            ["slot.back"] = "背部",
            ["slot.balaclava"] = "头套",
            ["slot.bandolier"] = "弹链",
            ["slot.belt"] = "腰带",
            ["slot.blindfold"] = "眼罩",
            ["slot.eyes"] = "眼镜",
            ["slot.feet"] = "鞋子",
            ["slot.hands"] = "手套",
            ["slot.hat"] = "帽子",
            ["slot.knees"] = "护膝",
            ["slot.mouth"] = "口罩",
            ["slot.neck"] = "项圈",
            ["slot.outertorso"] = "外衣",
            ["slot.thigh"] = "护腿（前）",
            ["slot.thighback"] = "护腿（后）",
            ["slot.torso"] = "上衣",
            ["slot.torsofront"] = "胸甲",
            ["slot.wraps"] = "绷带",

            ["about.title"] = "皮肤同步",
            ["about.desc"] = "为《Casualties: Unknown》提供自定义皮肤、配件、血液与多人同步。",
            ["about.version"] = "版本：{0}",
            ["about.sec_links"] = "链接",
            ["about.link_mod_repo"] = "皮肤 Mod 仓库",
            ["about.link_mod_video"] = "皮肤 Mod 演示视频",
            ["about.sec_credits"] = "开发人员",
            ["about.testers"] = "测试人员",
            ["about.sec_deps"] = "依赖与致谢",

            ["tip.pause_dial_desc"] = "点击打开皮肤同步 · 右键拖动调整表盘位置 · 滚轮调整大小",
            ["sec.pause_dial"] = "暂停表盘按钮",
            ["sw.pause_dial_auto_avoid"] = "智能避让重叠与拥挤缩放",
            ["fmt.pause_dial_angle"] = "表盘环绕角度：{0:0.#}°",
            ["fmt.pause_dial_radius"] = "轨道间距偏移：{0:+0.#;-0.#;0} px",
            ["fmt.pause_dial_scale"] = "表盘按钮大小：{0}%",
            ["btn.pause_dial_reset"] = "恢复默认表盘位置与大小",
            ["hint.pause_dial_drag"] = "提示：局内按 ESC 暂停后，可直接右键（或 Alt+左键）拖动表盘上的皮肤同步按钮换位，悬停滚轮调大小。",

            ["sec.wound_panel_colors"] = "医疗面板颜色（实时生效）",
            ["btn.wound_rgb_expand"] = "RGB 数值微调（点击展开）",
            ["btn.wound_rgb_collapse"] = "RGB 数值微调（点击收起）",
            ["btn.wound_palette_open"] = "调色盘",
            ["fmt.wound_palette_editing"] = "RGB 调色盘 · {0}",
            ["btn.wound_palette_close"] = "关闭",
            ["hint.wound_palette_popup"] = "拖动顶栏可移动 · ESC / 点外部暗区或 [×] 关闭",
            ["sw.wound_panel_colors_enable"] = "启用自定义医疗终端面板底色、图标线条与文字颜色",
            ["preset.wound_vanilla"] = "原版绿",
            ["preset.wound_glacier"] = "冰川蓝",
            ["preset.wound_amber"] = "琥珀金",
            ["preset.wound_sakura"] = "樱花粉",
            ["preset.wound_cyber"] = "赛博紫",
            ["preset.wound_crimson"] = "猩红警戒",
            ["preset.wound_mono"] = "霜白极简",
            ["lbl.wound_color_bg"] = "面板底色",
            ["lbl.wound_color_accent"] = "图标/线条",
            ["lbl.wound_color_text"] = "面板文字",
            ["lbl.wound_color_crit"] = "危急警示",
            ["btn.wound_panel_match_skin"] = "一键匹配当前皮肤色",
            ["btn.wound_panel_reset"] = "恢复原版绿",
            ["hint.wound_panel_colors"] = "提示：点击上方 #RRGGBB 调色盘按钮会弹出可拖动的局内 RGB 调色盘窗口，也可展开 RGB 数值微调手动拉杠；仅修改医疗终端屏底、图标线条与面板文字，中间身体图保持原版黑白红伤势显示。",

            ["lbl.search"] = "搜索：",
            ["lbl.acc_empty_badge"] = "[无配件]",
            ["fmt.acc_summary_badge"] = "[已启用 {0} / 共 {1}]",
            ["btn.filter_enabled_only"] = "仅看已启用",
            ["btn.collapse_all_items"] = "全部收起",
            ["fmt.search_match_count"] = "当前显示 {0} / {1} 项",
            ["msg.no_matching_accessories"] = "未找到匹配的配件，请调整关键词或筛选条件。",

            ["sec.dialogue_config"] = "台词配置",
            ["fmt.dlg_summary_badge"] = "[已自定义 {0} / 共 {1}]",
            ["lbl.dlg_mode"] = "合并模式：",
            ["btn.dlg_mode_replace"] = "替换 (replace)",
            ["btn.dlg_mode_append"] = "追加 (append)",
            ["lbl.dlg_text_color"] = "字幕颜色：",
            ["btn.apply"] = "应用",
            ["lbl.dlg_full_mouth"] = "满嘴字符：",
            ["lbl.dlg_underwater"] = "水下字符：",
            ["btn.dlg_save_chars"] = "保存字符",
            ["btn.dlg_filter_all"] = "全部",
            ["btn.dlg_filter_custom"] = "已自定义",
            ["btn.dlg_filter_lines"] = "角色台词",
            ["btn.dlg_filter_pause"] = "暂停语录",
            ["btn.show_all_matches"] = "展开剩余 {0} 项",
            ["btn.show_compact_matches"] = "仅看前 {0} 项",
            ["msg.no_matching_dialogue"] = "未找到匹配的台词条目，可按英文键名或中文台词内容搜索。",
            ["tag.dlg_custom"] = "[自定义]",
            ["tag.dlg_vanilla"] = "[原版]",
            ["scope.dlg_root"] = "通用",
            ["scope.dlg_pause"] = "暂停语录",
            ["fmt.dlg_entry_meta"] = "键名：{0}  ·  作用域：{1}  ·  当前 {2} 句",
            ["btn.dlg_save_entry"] = "保存到 dialogue.json",
            ["btn.dlg_revert_entry"] = "还原编辑",
            ["btn.dlg_restore_vanilla"] = "恢复原版",
            ["msg.dlg_saved_header"] = "已保存 dialogue.json 顶层设置并立即生效。",
            ["msg.dlg_saved_entry"] = "已保存台词「{0}」并立即生效。",
            ["msg.dlg_restored_entry"] = "已移除自定义台词「{0}」，恢复游戏原版。",
            ["msg.dlg_save_failed"] = "保存 dialogue.json 失败：{0}",
            ["msg.dlg_invalid_color"] = "无效色号，请输入 #RRGGBB（如 #8CE8FF）或清空恢复默认。",
            ["lbl.dlg_text_color_slot"] = "台词字幕颜色",
            ["fmt.dlg_palette_preview"] = "字幕预览：「这是游戏内角色说话的字幕颜色效果」",
            ["lbl.dlg_vanilla_compare_hdr"] = "游戏原话（共 {0} 句）：",
            ["lbl.dlg_vanilla_missing"] = "游戏原话：当前游戏语言包中无此原版键名",
            ["lbl.dlg_custom_edit_hdr"] = "当前自定义台词（每行一句，留空保存将恢复原版）：",
            ["lbl.dlg_vanilla_edit_hdr"] = "当前使用游戏原版台词（修改下方并保存即可自定义）：",
            ["fmt.dlg_header_orig_suffix"] = "  | 原: {0}",
            ["btn.dlg_fill_vanilla"] = "填入原话",
            ["btn.dlg_orig_expand"] = "展开剩余 {0} 句原话",
            ["btn.dlg_orig_collapse"] = "收起原话（仅看前 {0} 句）",
        };

        private static readonly Dictionary<string, string> _en = new Dictionary<string, string>
        {
            ["app.name"] = "Skin Sync",
            ["app.menu_button"] = "Skin Sync",
            ["bridge.status_by_skinsync"] = "Provided by SkinSync · v{0}",
            ["update.notice"] = "SkinSync update available: {0} (click to open releases)",
            ["tab.settings"] = "Settings",
            ["tab.skins"] = "Skins",
            ["tab.current"] = "Current Skin",
            ["tab.about"] = "About",
            ["status.current_skin"] = "Current skin: {0}",
            ["status.no_skin"] = "No skin selected",

            ["sec.hotkeys"] = "Hotkeys",
            ["sec.misc"] = "Misc",
            ["lbl.ui_scale"] = "Scale:",
            ["lbl.language"] = "UI language:",
            ["opt.language_auto"] = "Follow game",
            ["opt.language_zh"] = "Chinese",
            ["opt.language_en"] = "English",
            ["sw.show_log_in_console"] = "Show mod logs in game console",
            ["sw.accept_update_notice"] = "Accept update notifications",
            ["sec.visual"] = "Visual",
            ["sw.hide_game_wearables"] = "Hide game wearable sprites (keep armor / isolation logic)",
            ["sw.require_equipment"] = "Show requireWornSlot accessories only when wearing the slot equipment",
            ["sw.render_custom_blood"] = "Render custom blood from skin config (turn off to save performance)",
            ["sw.replace_menu_portrait"] = "Replace main menu & character select portraits (custom PNGs first)",
            ["sw.auto_gen_menu_portrait"] = "Auto-assemble 3-frame blinking main menu character from skin parts if no custom PNG",
            ["sw.auto_gen_select_portraits"] = "Auto-assemble all 3 character select slots & matching white outlines if no custom PNG",
            ["sw.replace_character_dialogue"] = "Replace in-game character voice subtitles & pause quotes from dialogue.json",
            ["sw.replace_wound_view"] = "Customize medical panel body silhouette, terminal colors & text colors",
            ["sw.auto_gen_wound_body"] = "Auto-generate vanilla-style white silhouette head & wings if no custom PNG",
            ["sw.tail_deform"] = "Enable tail deform (off = show plain sprite)",
            ["sw.vanilla_self"] = "Vanilla skin for myself (no custom skin on local player)",
            ["sw.vanilla_others"] = "Vanilla skin for everyone else",

            ["sec.sync"] = "Multiplayer sync",
            ["sync.no_together_hint"] = "Together multiplayer mod not found, multiplayer sync options are disabled",
            ["sync.network_off_hint"] = "Not in a multiplayer session, settings below apply once connected",
            ["lbl.sync_mode"] = "Sync strategy:",
            ["sync.mode_on_enter"] = "On enter (auto sync)",
            ["sync.mode_passive"] = "Passive (on change)",
            ["sw.sync_accessories"] = "Sync accessory overrides (toggle / offsets / Z)",
            ["sw.sync_tail"] = "Sync tail deform parameters",

            ["sw.skin_pack_sync"] = "Auto-sync missing player skin packs (session cache by default)",
            ["sw.skin_pack_persist"] = "Save received skin packs permanently to plugins/CustomSprites/ (off = session cache)",
            ["sw.allow_peers_persist"] = "Allow peers to permanently save my skin packs to disk (off = session cache only)",
            ["lbl.hotkey_toggle_panel"] = "Open / close panel:",
            ["lbl.hotkey_next_skin"] = "Next skin:",
            ["lbl.hotkey_prev_skin"] = "Previous skin:",
            ["lbl.hotkey_rescan"] = "Rescan skins:",
            ["btn.unbound"] = "Unbound",
            ["btn.press_a_key"] = "Press a new key...",
            ["btn.clear"] = "Clear",
            ["btn.cancel"] = "Cancel",

            ["btn.skin_in_use"] = "In use",
            ["btn.rescan"] = "Rescan",
            ["fmt.skins_count"] = "{0} skins",
            ["msg.no_skins"] = "No skin folders found under plugins/CustomSprites/.",
            ["btn.apply_skin"] = "Apply this skin",

            ["sec.accessories"] = "Accessories",
            ["sec.menu_dialogue"] = "Menu Portrait & Voice Subtitles",
            ["status.menu_portrait_detected"] = "Menu Portrait (Menu/): Custom assets detected (PNG takes priority)",
            ["status.menu_portrait_auto"] = "Menu Portrait (Menu/): No custom PNG (auto-assembling from skin parts)",
            ["status.menu_portrait_missing"] = "Menu Portrait (Menu/): Not configured (vanilla)",
            ["status.dialogue_loaded"] = "Voice Subtitles (dialogue.json): {0} line keys, {1} pause quote groups",
            ["status.dialogue_missing"] = "Voice Subtitles (dialogue.json): Not configured (vanilla)",
            ["status.wound_view_loaded"] = "Medical Panel (WoundView/): {0} custom body sprites, terminal theme: {1}",
            ["status.wound_view_auto"] = "Medical Panel (WoundView/): Body {0}, terminal theme: {1}",
            ["status.wound_body_auto"] = "auto-generated (vanilla B&W mask)",
            ["status.wound_body_vanilla"] = "vanilla",
            ["status.wound_view_missing"] = "Medical Panel (WoundView/): Not configured (vanilla)",
            ["status.wound_theme_global"] = "Live in-game override",
            ["status.wound_theme_yes"] = "Skin config active",
            ["status.wound_theme_no"] = "Vanilla green",
            ["btn.export_dialogue_template"] = "Export dialogue template",
            ["btn.reload_menu_dialogue"] = "Reload portrait / dialogue / medical",
            ["btn.open_wound_panel_colors"] = "Edit medical panel colors →",
            ["msg.dialogue_template_exported"] = "Exported template to skin folder: {0} (rename to dialogue.json to apply)",
            ["msg.dialogue_template_failed"] = "Export failed: {0}",
            ["msg.menu_dialogue_reloaded"] = "Reloaded menu portrait, dialogue, and medical panel config",
            ["msg.no_accessories"] = "No accessories.json for current skin (or empty).",
            ["msg.no_skin_yet"] = "No skin selected yet. Pick one in the Skins tab.",
            ["sw.on"] = "ON",
            ["sw.off"] = "OFF",

            ["sec.tail"] = "Tail Deform",
            ["lbl.tail_on"] = "[Enabled]",
            ["lbl.tail_off"] = "[Disabled]",
            ["tail.front_guard"] = "Front guard (prevent flipping to front)",
            ["tail.segments"] = "Segments",
            ["tail.iters"] = "Constraint iterations",
            ["tail.damping"] = "Damping",
            ["tail.speed_damping"] = "Speed damping (higher player speed -> more damping)",
            ["tail.stiffness"] = "Stiffness",
            ["tail.max_bend"] = "Max bend (deg)",
            ["tail.anchor_follow"] = "Anchor follow (1st joint)",
            ["tail.smoothness"] = "Smoothness",
            ["tail.max_step"] = "Max step",
            ["tail.max_fixed_dt"] = "Sub-step limit",
            ["tail.front_guard_margin"] = "Front guard margin",
            ["tail.gravity_x"] = "Gravity X",
            ["tail.gravity_y"] = "Gravity Y",
            ["tail.wind_freq"] = "Wind freq",
            ["tail.wind_amp"] = "Wind amp",
            ["tail.speed_disturb"] = "Speed disturb",
            ["tail.reset"] = "Reset to defaults",
            ["tail.confirm_reset"] = "Confirm reset",

            ["acc.enabled"] = "Enable accessory",
            ["acc.off_x"] = "Offset X (px)",
            ["acc.off_y"] = "Offset Y (px)",
            ["acc.rotation"] = "Rotation (deg)",
            ["acc.z_order"] = "Z order",
            ["acc.require_slot"] = "Requires equipment: {0}",

            ["slot.arms"] = "Arms",
            ["slot.back"] = "Back",
            ["slot.balaclava"] = "Balaclava",
            ["slot.bandolier"] = "Bandolier",
            ["slot.belt"] = "Belt",
            ["slot.blindfold"] = "Blindfold",
            ["slot.eyes"] = "Eyewear",
            ["slot.feet"] = "Feet",
            ["slot.hands"] = "Hands",
            ["slot.hat"] = "Hat",
            ["slot.knees"] = "Knees",
            ["slot.mouth"] = "Mouth",
            ["slot.neck"] = "Neck",
            ["slot.outertorso"] = "Outer torso",
            ["slot.thigh"] = "Thigh (front)",
            ["slot.thighback"] = "Thigh (back)",
            ["slot.torso"] = "Torso",
            ["slot.torsofront"] = "Torso front",
            ["slot.wraps"] = "Wraps",

            ["about.title"] = "Skin Sync",
            ["about.desc"] = "Custom skins, accessories, blood and multiplayer sync for Casualties: Unknown.",
            ["about.version"] = "Version: {0}",
            ["about.sec_links"] = "Links",
            ["about.link_mod_repo"] = "Skin Mod repository",
            ["about.link_mod_video"] = "Skin Mod demo video",
            ["about.sec_credits"] = "Developers",
            ["about.testers"] = "Playtesters",
            ["about.sec_deps"] = "Dependencies & thanks",

            ["tip.pause_dial_desc"] = "Click to open Skin Sync · Right-drag to move around dial · Scroll to resize",
            ["sec.pause_dial"] = "Pause Dial Button",
            ["sw.pause_dial_auto_avoid"] = "Smart overlap avoidance & crowd scaling",
            ["fmt.pause_dial_angle"] = "Dial angle: {0:0.#}°",
            ["fmt.pause_dial_radius"] = "Orbit radius offset: {0:+0.#;-0.#;0} px",
            ["fmt.pause_dial_scale"] = "Dial button scale: {0}%",
            ["btn.pause_dial_reset"] = "Reset dial position & scale",
            ["hint.pause_dial_drag"] = "Tip: While paused in-game (ESC), right-drag (or Alt+drag) the dial button to move it, or scroll over it to resize.",

            ["sec.wound_panel_colors"] = "Medical Panel Colors (Live)",
            ["btn.wound_rgb_expand"] = "RGB Sliders (Click to expand)",
            ["btn.wound_rgb_collapse"] = "RGB Sliders (Click to collapse)",
            ["btn.wound_palette_open"] = "Picker",
            ["fmt.wound_palette_editing"] = "RGB Color Picker · {0}",
            ["btn.wound_palette_close"] = "Close",
            ["hint.wound_palette_popup"] = "Drag title to move · ESC, click outside, or [×] to close",
            ["sw.wound_panel_colors_enable"] = "Enable custom medical terminal background, icon/line & text colors",
            ["preset.wound_vanilla"] = "Vanilla",
            ["preset.wound_glacier"] = "Glacier",
            ["preset.wound_amber"] = "Amber",
            ["preset.wound_sakura"] = "Sakura",
            ["preset.wound_cyber"] = "Cyber",
            ["preset.wound_crimson"] = "Crimson",
            ["preset.wound_mono"] = "Mono",
            ["lbl.wound_color_bg"] = "Panel BG",
            ["lbl.wound_color_accent"] = "Icons/Bars",
            ["lbl.wound_color_text"] = "Panel Text",
            ["lbl.wound_color_crit"] = "Crit Alert",
            ["btn.wound_panel_match_skin"] = "Match active skin",
            ["btn.wound_panel_reset"] = "Reset to vanilla",
            ["hint.wound_panel_colors"] = "Tip: Click the #RRGGBB Picker button to open the floating RGB color picker popup, or expand RGB Sliders for manual tuning. Center body stays in vanilla B&W/red injury style.",

            ["lbl.search"] = "Search:",
            ["lbl.acc_empty_badge"] = "[None]",
            ["fmt.acc_summary_badge"] = "[{0}/{1} enabled]",
            ["btn.filter_enabled_only"] = "Enabled only",
            ["btn.collapse_all_items"] = "Collapse all",
            ["fmt.search_match_count"] = "Showing {0} / {1}",
            ["msg.no_matching_accessories"] = "No matching accessories. Try another keyword or filter.",

            ["sec.dialogue_config"] = "Dialogue Config",
            ["fmt.dlg_summary_badge"] = "[{0} custom / {1} total]",
            ["lbl.dlg_mode"] = "Merge mode:",
            ["btn.dlg_mode_replace"] = "Replace",
            ["btn.dlg_mode_append"] = "Append",
            ["lbl.dlg_text_color"] = "Subtitle color:",
            ["btn.apply"] = "Apply",
            ["lbl.dlg_full_mouth"] = "Full-mouth:",
            ["lbl.dlg_underwater"] = "Underwater:",
            ["btn.dlg_save_chars"] = "Save chars",
            ["btn.dlg_filter_all"] = "All",
            ["btn.dlg_filter_custom"] = "Custom",
            ["btn.dlg_filter_lines"] = "Lines",
            ["btn.dlg_filter_pause"] = "Pause",
            ["btn.show_all_matches"] = "Show remaining {0}",
            ["btn.show_compact_matches"] = "Show top {0}",
            ["msg.no_matching_dialogue"] = "No matching dialogue entries. Search by key or line text.",
            ["tag.dlg_custom"] = "[Custom]",
            ["tag.dlg_vanilla"] = "[Vanilla]",
            ["scope.dlg_root"] = "General",
            ["scope.dlg_pause"] = "Pause",
            ["fmt.dlg_entry_meta"] = "Key: {0}  ·  Scope: {1}  ·  {2} active lines",
            ["btn.dlg_save_entry"] = "Save to dialogue.json",
            ["btn.dlg_revert_entry"] = "Revert",
            ["btn.dlg_restore_vanilla"] = "Restore vanilla",
            ["msg.dlg_saved_header"] = "Saved dialogue.json header settings.",
            ["msg.dlg_saved_entry"] = "Saved dialogue '{0}'.",
            ["msg.dlg_restored_entry"] = "Removed custom '{0}' and restored vanilla.",
            ["msg.dlg_save_failed"] = "Failed to save dialogue.json: {0}",
            ["msg.dlg_invalid_color"] = "Invalid color hex. Use #RRGGBB (e.g. #8CE8FF) or clear for default.",
            ["lbl.dlg_text_color_slot"] = "Subtitle Color",
            ["fmt.dlg_palette_preview"] = "Preview: \"In-game character subtitle color preview\"",
            ["lbl.dlg_vanilla_compare_hdr"] = "Original vanilla lines ({0}):",
            ["lbl.dlg_vanilla_missing"] = "Original vanilla lines: key not found in active game language",
            ["lbl.dlg_custom_edit_hdr"] = "Custom lines (one per row; save empty to restore vanilla):",
            ["lbl.dlg_vanilla_edit_hdr"] = "Using vanilla lines (edit below and save to customize):",
            ["fmt.dlg_header_orig_suffix"] = "  | Orig: {0}",
            ["btn.dlg_fill_vanilla"] = "Copy vanilla",
            ["btn.dlg_orig_expand"] = "Show {0} more original lines",
            ["btn.dlg_orig_collapse"] = "Collapse (first {0})",
        };

        private static Dictionary<string, string> _cachedDict;
        private static int _cachedFrame = -1;

        private static Dictionary<string, string> Current
        {
            get
            {
                int frame = Time.frameCount;
                if (_cachedDict != null && _cachedFrame == frame)
                {
                    return _cachedDict;
                }
                _cachedDict = UseChinese() ? _zh : _en;
                _cachedFrame = frame;
                return _cachedDict;
            }
        }

        /// <summary>使当前帧缓存的激活语言字典立即失效。</summary>
        internal static void InvalidateCache()
        {
            _cachedDict = null;
            _cachedFrame = -1;
        }

        private static bool UseChinese()
        {
            switch (NormalizeLanguageMode(SkinSync.Settings?.PreferredLanguage?.Value))
            {
                case "zh":
                    return true;
                case "en":
                    return false;
                default:
                    return IsChineseLocaleName(ReadCurrentLanguageName());
            }
        }

        private static string ReadCurrentLanguageName()
        {
            string name = null;
            try { name = Locale.currentLangName; } catch { }
            if (string.IsNullOrEmpty(name))
            {
                try { name = PlayerPrefs.GetString("locale"); } catch { }
            }
            return name;
        }

        internal static string NormalizeLanguageMode(string mode)
        {
            if (string.IsNullOrWhiteSpace(mode)) return "auto";
            mode = mode.Trim().ToLowerInvariant();
            return mode == "zh" || mode == "en" ? mode : "auto";
        }

        private static bool IsChineseLocaleName(string name)
        {
            string normalized = StripRichText(name).Trim();
            if (string.IsNullOrEmpty(normalized))
            {
                return false;
            }

            // "WC" 为创意工坊中文汉化模组常见的语言包名前缀
            if (normalized.StartsWith("zh", System.StringComparison.OrdinalIgnoreCase)
                || normalized.StartsWith("WC", System.StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            for (int i = 0; i < ChineseKeywords.Length; i++)
            {
                if (normalized.IndexOf(ChineseKeywords[i], System.StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }

            return false;
        }

        private static string StripRichText(string value)
        {
            if (string.IsNullOrEmpty(value) || value.IndexOf('<') < 0)
            {
                return value ?? string.Empty;
            }

            var sb = new System.Text.StringBuilder(value.Length);
            bool inTag = false;
            for (int i = 0; i < value.Length; i++)
            {
                char ch = value[i];
                if (ch == '<')
                {
                    inTag = true;
                    continue;
                }
                if (ch == '>')
                {
                    inTag = false;
                    continue;
                }
                if (!inTag)
                {
                    sb.Append(ch);
                }
            }

            return sb.ToString();
        }

        internal static string T(string key)
        {
            return Current.TryGetValue(key, out var v) ? v : key;
        }

        internal static string F(string key, params object[] args)
        {
            string fmt = T(key);
            try { return string.Format(fmt, args); }
            catch { return fmt; }
        }

        /// <summary>返回装备槽位 ID 的本地化名称，未知槽位原样返回。</summary>
        internal static string LocalizeWearSlot(string slot)
        {
            if (string.IsNullOrEmpty(slot)) return "";
            return Current.TryGetValue("slot." + slot, out var v) ? v : slot;
        }
    }
}
