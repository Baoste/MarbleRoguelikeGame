using UnityEngine;

namespace MarblesECS.Presentation
{
    public sealed partial class MarbleGameHud
    {
        private void DrawLaunch()
        {
            var quote = Controller.QuoteShot(flow);
            var session = Controller.Session;
            string value = $"每珠 {quote.Cost:0.#} 血 / {quote.BaseValue:0.#} 基础分";
            if (session.Production.RequiresFullSupply)
                GUILayout.Label($"供料 {session.OriginalMarblesLaunched}/{session.Production.OriginalMarbleQuota}　{value}");
            else
            {
                GUILayout.Label($"抽血档位 {Mathf.RoundToInt(flow * 100)}%　{value}");
                float next = GUILayout.HorizontalSlider(flow, 0, 1);
                if (!Mathf.Approximately(next, flow)) { flow = next; Controller.SetFlow(flow); }
            }
            bool autoMove = GUILayout.Toggle(Controller.AutoMoveLauncher, "发射口自动往返");
            Controller.AutoMoveLauncher = autoMove;
            GUILayout.Label("发射口横移 / A D");
            GUI.enabled = !autoMove;
            float z = Controller.LauncherLocalPosition.z;
            float half = Controller.LauncherMoveHalfWidth;
            float aim = GUILayout.HorizontalSlider(z, Controller.LauncherCenterZ - half,
                Controller.LauncherCenterZ + half);
            if (!Mathf.Approximately(aim, z)) Controller.SetLauncherPosition(aim);
            GUI.enabled = !Controller.Paused;
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("发射一颗 Fire")) Controller.FireOnce();
            if (GUILayout.Button(autoFire ? "停止连发" : "持续发射"))
            { autoFire = !autoFire; Controller.SetFireHeld(autoFire); }
            GUILayout.EndHorizontal();
            GUI.enabled = true;
            if (session.Production.RequiresFullSupply)
                GUILayout.Label("发完原珠并等场内弹珠离场后自动结算。");
            else
            {
                GUI.enabled = !Controller.Paused && session.CanCashOut;
                if (GUILayout.Button("结束生产并结算"))
                { autoFire = false; Controller.SetFireHeld(false); Controller.CashOut(); }
                GUI.enabled = true;
                GUILayout.Label(session.CanCashOut ? "目标已达成。结算会停止供血，等待场内弹珠排空。" : "达到本回合目标后，可以结束生产并结算。");
            }
            GUILayout.Label(lastScore);
        }


    }
}
