"""验证 /guild/enumerate 穷举简易打法接口与 /simulate 的一致性。

先启动已准备好游戏数据的服务端，再执行：
    python scripts/test_guild_enumerate.py http://127.0.0.1:8080
"""

import json
import sys
import unittest
import urllib.error
import urllib.request


# 6 位角色 -> C(6, 5) = 6 支队伍 x 32 种 O/A 打法 = 192 场模拟
DEFAULT_ROSTER = [131101, 128301, 100101, 129701, 101101, 115001]
DEFAULT_ENEMY_ID = 401708402
EXPLICIT_ZERO_ENHANCE = {
    "TalentSkillLevels": {"1": 0, "2": 0, "3": 0, "4": 0, "5": 0},
    "TalentSkillNodeLevels": {},
    "MasterSkillNodeLevels": {},
    "RoleMastery": {},
}


def post_json(base_url, path, payload, timeout=180):
    data = json.dumps(payload).encode("utf-8")
    req = urllib.request.Request(
        base_url + path,
        data=data,
        headers={"Content-Type": "application/json"},
    )
    opener = urllib.request.build_opener(urllib.request.ProxyHandler({}))
    try:
        with opener.open(req, timeout=timeout) as resp:
            return resp.status, json.loads(resp.read().decode("utf-8"))
    except urllib.error.HTTPError as err:
        body = err.read().decode("utf-8", errors="replace")
        try:
            parsed = json.loads(body)
        except Exception:
            parsed = {"raw": body}
        return err.code, parsed


class GuildEnumerateTests(unittest.TestCase):
    base_url = None

    def setUp(self):
        if not self.base_url:
            self.skipTest("请提供服务端地址，例如 http://127.0.0.1:8080")

    def test_validation_rejects_invalid_requests(self):
        cases = [
            ("missing enemy", {"Roster": DEFAULT_ROSTER[:5], "IsGuildBattle": True}),
            ("unknown enemy", {"Roster": DEFAULT_ROSTER[:5], "GuildEnemyList": [999999999]}),
            ("invalid team size", {"Roster": DEFAULT_ROSTER[:5], "GuildEnemyList": [DEFAULT_ENEMY_ID], "TeamSize": 6}),
            ("too few distinct units", {"Roster": [100101, 128301], "GuildEnemyList": [DEFAULT_ENEMY_ID]}),
            (
                "duplicate unit in explicit team",
                {
                    "Teams": [[100101, 100101, 128301, 129701, 131101]],
                    "GuildEnemyList": [DEFAULT_ENEMY_ID],
                },
            ),
            (
                "max combinations guard",
                {
                    "Roster": DEFAULT_ROSTER,
                    "GuildEnemyList": [DEFAULT_ENEMY_ID],
                    "MaxCombinations": 5,
                },
            ),
        ]

        for name, payload in cases:
            with self.subTest(case=name):
                status, _ = post_json(self.base_url, "/guild/enumerate", payload, timeout=30)
                self.assertEqual(status, 400, f"{name} 预期返回 400，实际 {status}")

    def test_enumerate_6_choose_5_and_cross_check_simulate(self):
        payload = {
            "Roster": DEFAULT_ROSTER,
            "TeamSize": 5,
            "ToMaxUnitAttr": True,
            "GuildEnemyList": [DEFAULT_ENEMY_ID],
            "IsGuildBattle": True,
            "BattleTime": 90,
            "Settings": {"UseFixedRandomSeed": True, "RandomSeed": 666},
            "SampleCount": 1,
            "IncludeAllStrategies": False,
            **EXPLICIT_ZERO_ENHANCE,
        }
        status, resp = post_json(self.base_url, "/guild/enumerate", payload)
        self.assertEqual(status, 200, resp)
        self.assertTrue(resp["Success"], resp.get("Message"))
        self.assertEqual(resp["TotalCombinations"], 6)
        self.assertEqual(resp["TotalTeams"], 6)
        self.assertEqual(resp["TotalSimulations"], 192)
        self.assertEqual(resp["SampleCount"], 1)
        self.assertEqual(resp["UsedSeeds"], [666])
        self.assertEqual(len(resp["Results"]), 6)

        for idx, team_res in enumerate(resp["Results"]):
            self.assertEqual(team_res["Rank"], idx + 1)
            self.assertEqual(len(team_res["UnitIds"]), 5)
            self.assertEqual(len(team_res["FrontToBackUnitIds"]), 5)
            self.assertEqual(team_res["UnitIds"], list(reversed(team_res["FrontToBackUnitIds"])))
            self.assertIsNone(team_res.get("Strategies"))

            code = team_res["BestStrategy"]
            toggles = team_res["BestSetToggles"]
            self.assertEqual(len(code), 5)
            self.assertTrue(all(c in ("O", "A") for c in code))
            self.assertEqual(len(toggles), 5)
            # BestStrategy 从左到右为 5->1，BestSetToggles 为 1->5
            expected_code = "".join("O" if t else "A" for t in reversed(toggles))
            self.assertEqual(code, expected_code)
            self.assertGreater(team_res["BestDamage"], 0)

        # 使用第一名队伍的配置直连 /simulate 校验伤害和 5->1 / 1->5 顺序完全一致
        top = resp["Results"][0]
        sim_req = [
            {
                "PlayerList": [{"unitId": uid} for uid in top["FrontToBackUnitIds"]],
                "GuildEnemyList": [DEFAULT_ENEMY_ID],
                "IsGuildBattle": True,
                "ToMaxUnitAttr": True,
                "BattleTime": 90,
                "TalentFullInfo": True,
                "IsAutoMode": True,
                "IsSetMode": False,
                "IsSemanMode": False,
                "UseSequenceUB": False,
                "IsSkipping": True,
                "CalcStats": 1,
                "NeedOnceResult": True,
                "SetToggles": top["BestSetToggles"],
                "Settings": {"UseFixedRandomSeed": True, "RandomSeed": resp["UsedSeeds"][0]},
                **EXPLICIT_ZERO_ENHANCE,
            }
        ]
        sim_status, sim_resp = post_json(self.base_url, "/simulate", sim_req)
        self.assertEqual(sim_status, 200, sim_resp)
        self.assertEqual(len(sim_resp), 1)
        self.assertTrue(sim_resp[0]["Success"], sim_resp[0].get("Message"))
        self.assertEqual(sim_resp[0]["OnceResult"]["currentDamage"], top["BestDamage"])
        self.assertEqual(sim_resp[0]["Stats"]["TotalDamage"], top["BestDamage"])

    def test_include_all_32_strategies(self):
        payload = {
            "Teams": [DEFAULT_ROSTER[:5]],
            "ToMaxUnitAttr": True,
            "GuildEnemyList": [DEFAULT_ENEMY_ID],
            "IsGuildBattle": True,
            "BattleTime": 90,
            "Settings": {"UseFixedRandomSeed": True, "RandomSeed": 666},
            "SampleCount": 1,
            "IncludeAllStrategies": True,
            **EXPLICIT_ZERO_ENHANCE,
        }
        status, resp = post_json(self.base_url, "/guild/enumerate", payload)
        self.assertEqual(status, 200, resp)
        self.assertTrue(resp["Success"], resp.get("Message"))
        self.assertEqual(resp["TotalSimulations"], 32)
        team = resp["Results"][0]
        strategies = team["Strategies"]
        self.assertEqual(len(strategies), 32)

        codes = {s["Strategy"] for s in strategies}
        self.assertEqual(len(codes), 32)
        self.assertIn("OOOOO", codes)
        self.assertIn("AAAAA", codes)
        self.assertEqual(strategies[0]["Strategy"], team["BestStrategy"])
        self.assertEqual(strategies[0]["Damage"], team["BestDamage"])
        distinct_damages = {s["Damage"] for s in strategies}
        self.assertGreater(len(distinct_damages), 1, "32 种 O/A 组合应产生差异化的伤害结果")

        # 抽样校验非全 O / 全 A 的混合打法 (例如 OAOAO 或排名居中的策略) 与 /simulate 一致
        mid = next((s for s in strategies if "O" in s["Strategy"] and "A" in s["Strategy"]), strategies[1])
        sim_mid_req = [
            {
                "PlayerList": [{"unitId": uid} for uid in team["FrontToBackUnitIds"]],
                "GuildEnemyList": [DEFAULT_ENEMY_ID],
                "IsGuildBattle": True,
                "ToMaxUnitAttr": True,
                "BattleTime": 90,
                "TalentFullInfo": True,
                "IsAutoMode": True,
                "IsSetMode": False,
                "IsSemanMode": False,
                "UseSequenceUB": False,
                "IsSkipping": True,
                "CalcStats": 0,
                "NeedOnceResult": True,
                "SetToggles": mid["SetToggles"],
                "Settings": {"UseFixedRandomSeed": True, "RandomSeed": resp["UsedSeeds"][0]},
                **EXPLICIT_ZERO_ENHANCE,
            }
        ]
        mid_status, mid_resp = post_json(self.base_url, "/simulate", sim_mid_req)
        self.assertEqual(mid_status, 200, mid_resp)
        self.assertTrue(mid_resp[0]["Success"], mid_resp[0].get("Message"))
        self.assertEqual(mid_resp[0]["OnceResult"]["currentDamage"], mid["Damage"])

    def test_multiseed_and_chunk_consistency(self):
        base_payload = {
            "Roster": DEFAULT_ROSTER,
            "TeamSize": 5,
            "ToMaxUnitAttr": True,
            "GuildEnemyList": [DEFAULT_ENEMY_ID],
            "IsGuildBattle": True,
            "BattleTime": 90,
            "Settings": {"UseFixedRandomSeed": False, "RandomSeed": 666},
            "SampleCount": 2,
            **EXPLICIT_ZERO_ENHANCE,
        }

        s1, chunk1 = post_json(
            self.base_url,
            "/guild/enumerate",
            {**base_payload, "TeamOffset": 0, "TeamLimit": 3},
        )
        self.assertEqual(s1, 200, chunk1)
        used_seeds = chunk1["UsedSeeds"]
        self.assertEqual(len(used_seeds), 2)
        self.assertEqual(chunk1["TotalTeams"], 3)
        self.assertEqual(chunk1["TotalCombinations"], 6)

        s2, chunk2 = post_json(
            self.base_url,
            "/guild/enumerate",
            {**base_payload, "TeamOffset": 3, "TeamLimit": 3, "Seeds": used_seeds},
        )
        self.assertEqual(s2, 200, chunk2)
        self.assertEqual(chunk2["UsedSeeds"], used_seeds)
        self.assertEqual(chunk2["TotalTeams"], 3)

        sf, full = post_json(
            self.base_url,
            "/guild/enumerate",
            {**base_payload, "Seeds": used_seeds},
        )
        self.assertEqual(sf, 200, full)
        self.assertEqual(full["TotalSimulations"], 6 * 32 * 2)

        chunk_by_team = {
            tuple(r["FrontToBackUnitIds"]): r
            for r in chunk1["Results"] + chunk2["Results"]
        }
        full_by_team = {tuple(r["FrontToBackUnitIds"]): r for r in full["Results"]}
        self.assertEqual(set(chunk_by_team.keys()), set(full_by_team.keys()))
        for key, f_item in full_by_team.items():
            c_item = chunk_by_team[key]
            self.assertEqual(c_item["BestStrategy"], f_item["BestStrategy"])
            self.assertEqual(c_item["BestDamage"], f_item["BestDamage"])
            self.assertEqual(c_item["BestWinCount"], f_item["BestWinCount"])
            self.assertEqual(c_item["BestMinDamage"], f_item["BestMinDamage"])
            self.assertEqual(c_item["BestMaxDamage"], f_item["BestMaxDamage"])

    def test_minimal_defaults_without_explicit_enhance_or_settings(self):
        payload = {
            "Teams": [DEFAULT_ROSTER[:5]],
            "GuildEnemyList": [DEFAULT_ENEMY_ID],
        }
        status, resp = post_json(self.base_url, "/guild/enumerate", payload)
        self.assertEqual(status, 200, resp)
        self.assertTrue(resp["Success"], resp.get("Message"))
        self.assertEqual(resp["TotalTeams"], 1)
        self.assertEqual(resp["TotalSimulations"], 32)
        self.assertEqual(resp["SampleCount"], 1)
        self.assertGreater(resp["Results"][0]["BestDamage"], 0)
        self.assertEqual(len(resp["Results"][0]["BestStrategy"]), 5)

    def test_auto_off_31_and_full_63_strategies(self):
        base_req = {
            "Teams": [DEFAULT_ROSTER[:5]],
            "ToMaxUnitAttr": True,
            "GuildEnemyList": [DEFAULT_ENEMY_ID],
            "IsGuildBattle": True,
            "BattleTime": 90,
            "Settings": {"UseFixedRandomSeed": True, "RandomSeed": 666},
            "SampleCount": 1,
            "IncludeAllStrategies": True,
            **EXPLICIT_ZERO_ENHANCE,
        }

        s31, r31 = post_json(self.base_url, "/guild/enumerate", {**base_req, "StrategyScope": 1})
        self.assertEqual(s31, 200, r31)
        self.assertTrue(r31["Success"], r31.get("Message"))
        self.assertEqual(r31["TotalSimulations"], 31)
        strats31 = r31["Results"][0]["Strategies"]
        self.assertEqual(len(strats31), 31)
        self.assertNotIn("OOOOO", {s["Strategy"] for s in strats31})
        self.assertIn("XXXXX", {s["Strategy"] for s in strats31})
        self.assertTrue(all(not s["IsAutoMode"] for s in strats31))
        self.assertTrue(all(all(c in ("O", "X") for c in s["Strategy"]) for s in strats31))

        s63, r63 = post_json(self.base_url, "/guild/enumerate", {**base_req, "StrategyScope": 2})
        self.assertEqual(s63, 200, r63)
        self.assertTrue(r63["Success"], r63.get("Message"))
        self.assertEqual(r63["TotalSimulations"], 63)
        team63 = r63["Results"][0]
        strats63 = team63["Strategies"]
        self.assertEqual(len(strats63), 63)
        codes63 = {s["Strategy"] for s in strats63}
        self.assertEqual(len(codes63), 63)
        self.assertIn("OOOOO", codes63)
        self.assertIn("AAAAA", codes63)
        self.assertIn("XXXXX", codes63)

        # 抽样校验一条含 X 的打法 (IsAutoMode=false) 与 /simulate 结果一致
        sample_ox = next(s for s in strats63 if "X" in s["Strategy"] and "O" in s["Strategy"])
        self.assertFalse(sample_ox["IsAutoMode"])
        sim_ox_req = [
            {
                "PlayerList": [{"unitId": uid} for uid in team63["FrontToBackUnitIds"]],
                "GuildEnemyList": [DEFAULT_ENEMY_ID],
                "IsGuildBattle": True,
                "ToMaxUnitAttr": True,
                "BattleTime": 90,
                "TalentFullInfo": True,
                "IsAutoMode": False,
                "IsSetMode": False,
                "IsSemanMode": False,
                "UseSequenceUB": False,
                "IsSkipping": True,
                "CalcStats": 0,
                "NeedOnceResult": True,
                "SetToggles": sample_ox["SetToggles"],
                "Settings": {"UseFixedRandomSeed": True, "RandomSeed": r63["UsedSeeds"][0]},
                **EXPLICIT_ZERO_ENHANCE,
            }
        ]
        ox_status, ox_resp = post_json(self.base_url, "/simulate", sim_ox_req)
        self.assertEqual(ox_status, 200, ox_resp)
        self.assertTrue(ox_resp[0]["Success"], ox_resp[0].get("Message"))
        self.assertEqual(ox_resp[0]["OnceResult"]["currentDamage"], sample_ox["Damage"])

        bad_status, _ = post_json(
            self.base_url,
            "/guild/enumerate",
            {**base_req, "StrategyScope": 99},
            timeout=30,
        )
        self.assertEqual(bad_status, 400)


if __name__ == "__main__":
    if len(sys.argv) > 1 and not sys.argv[1].startswith("-"):
        GuildEnumerateTests.base_url = sys.argv.pop(1).rstrip("/")
    else:
        GuildEnumerateTests.base_url = "http://127.0.0.1:8080"
    unittest.main()
