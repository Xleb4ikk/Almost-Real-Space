using System;
using System.IO;
using System.Threading;
using UnityEditor;
using UnityEngine;

namespace Galilego.Universe.EditorTools
{
    /// <summary>
    /// StarSystemAuthoring inspector: "Generate ephemerides" bakes on a background
    /// thread (RunBake is thread-safe: pure body maths, no Unity API; the system is
    /// not mutated on the main thread during baking — buttons are disabled). Progress
    /// is polled via EditorApplication.update: Unity API is called from the main thread
    /// only. Cancellation goes through the baker's cancelled(). Errors
    /// (ValidateBakeable, Hill, files) raise a loud dialog — the baker never fails silently.
    /// </summary>
    [CustomEditor(typeof(StarSystemAuthoring))]
    public sealed class StarSystemAuthoringEditor : Editor
    {
        private static volatile bool baking;
        private static double progress;
        private static volatile bool cancelRequested;
        private static Thread worker;
        private static Exception workerError;
        private static bool cancelledByUser;
        private static string doneSummary;

        public override void OnInspectorGUI()
        {
            using (new EditorGUI.DisabledScope(baking))
            {
                DrawDefaultInspector();
            }

            EditorGUILayout.Space(8);
            StarSystemAuthoring auth = (StarSystemAuthoring)target;

            // The enum is rendered as a popup by DrawDefaultInspector; the help box
            // makes the contract explicit (RKN12 is conservative-gravity only and
            // never changes the spacecraft runtime path).
            if (auth.Integrator == BakeIntegrator.Rkn1210Adaptive)
            {
                EditorGUILayout.HelpBox(
                    "RKN12(10): адаптивный интегратор выпечки только для консервативной гравитации N тел. " +
                    "Runtime корабля остаётся DOP853; drag/тяга/переменная масса сюда не передаются. " +
                    "Dop853Fixed (0) — default для всех старых сцен.",
                    MessageType.Info);
            }

            using (new EditorGUI.DisabledScope(baking))
            {
                if (GUILayout.Button("Сгенерировать эфемериды (" + auth.SpanYears + " лет)"))
                {
                    StartBake(auth);
                }
            }

            if (baking)
            {
                if (GUILayout.Button("Отмена"))
                {
                    cancelRequested = true;
                }

                Rect barRect = EditorGUILayout.GetControlRect();
                EditorGUI.ProgressBar(barRect, (float)Volatile.Read(ref progress), "Выпечка: " + (Volatile.Read(ref progress) * 100d).ToString("F1") + "%");
            }

            if (workerError != null)
            {
                EditorGUILayout.HelpBox(workerError.Message, MessageType.Error);
            }

            if (doneSummary != null)
            {
                EditorGUILayout.HelpBox(doneSummary, MessageType.Info);
            }
        }

        private void StartBake(StarSystemAuthoring auth)
        {
            // System assembly and all content validation (Hill, bakeable) run on the
            // main thread: exceptions are shown as a dialog before baking starts.
            SystemBlueprint blueprint;
            try
            {
                blueprint = auth.BuildBlueprint();
            }
            catch (Exception ex)
            {
                EditorUtility.DisplayDialog("Система не собрана", ex.Message, "OK");
                return;
            }

            StarSystem sys;
            try
            {
                sys = blueprint.Build(auth.ValidationMode);
                auth.AttachDe441Perturbers(sys);
            }
            catch (InvalidOperationException ex)
            {
                EditorUtility.DisplayDialog("Система нестабильна/некорректна", ex.Message, "OK");
                return;
            }
            catch (System.IO.FileNotFoundException ex)
            {
                EditorUtility.DisplayDialog("Нет файла возмущающих тел DE441", ex.Message, "OK");
                return;
            }

            BakeConfig config = auth.CreateBakeConfig();
            Func<OrbitingBody, double> segmentLengthFor = auth.ResolveSegmentLengthFor(config);

            string folder = auth.OutputFolder ?? "Assets/StreamingAssets/Ephemerides";
            string absolute = ResolveProjectPath(folder);
            int spanYears = auth.SpanYears;
            bool compress = auth.CompressFiles;

            progress = 0d;
            cancelRequested = false;
            workerError = null;
            cancelledByUser = false;
            doneSummary = null;
            baking = true;

            worker = new Thread(() =>
            {
                try
                {
                    var files = EphemerisBaker.BakeToFiles(
                        sys, absolute, spanYears, config,
                        segmentLengthFor,
                        f => Volatile.Write(ref progress, f),
                        () => cancelRequested,
                        compress);
                    long total = 0L;
                    foreach (var kv in files)
                    {
                        total += new FileInfo(kv.Value.FilePath).Length;
                    }

                    doneSummary = "Готово: " + files.Count + " файлов, " +
                        (total / 1048576.0).ToString("F1") + " МБ (" + (compress ? "BG3" : "BE2") +
                        ") за " + spanYears + " лет → " + folder;
                }
                catch (OperationCanceledException)
                {
                    cancelledByUser = true;
                }
                catch (Exception ex)
                {
                    workerError = ex;
                }
            });
            worker.IsBackground = true;
            worker.Start();
            EditorApplication.update += Poll;
        }

        private static void Poll()
        {
            if (baking)
            {
                EditorUtility.DisplayProgressBar(
                    "Выпечка эфемерид",
                    (Volatile.Read(ref progress) * 100d).ToString("F1") + "%",
                    (float)Volatile.Read(ref progress));
                RepaintAll();
                return;
            }

            EditorUtility.ClearProgressBar();
            EditorApplication.update -= Poll;

            if (workerError != null)
            {
                Debug.LogError("Выпечка эфемерид упала: " + workerError);
                EditorUtility.DisplayDialog("Выпечка эфемерид упала", workerError.Message, "OK");
            }
            else if (cancelledByUser)
            {
                EditorUtility.DisplayDialog("Выпечка отменена", "Файлы могут быть неполными — перегенерируйте.", "OK");
            }
            else if (doneSummary != null)
            {
                AssetDatabase.Refresh();
                EditorUtility.DisplayDialog("Выпечка эфемерид", doneSummary, "OK");
            }

            RepaintAll();
        }

        private static void RepaintAll()
        {
            foreach (StarSystemAuthoring a in UnityEngine.Object.FindObjectsByType<StarSystemAuthoring>(FindObjectsSortMode.None))
            {
                EditorUtility.SetDirty(a);
            }
        }

        /// <summary>Project path: "Assets/..." resolves from the project root, otherwise used as is.</summary>
        private static string ResolveProjectPath(string folder)
        {
            if (Path.IsPathRooted(folder))
            {
                return folder;
            }

            string projectRoot = Directory.GetParent(Application.dataPath).FullName;
            return Path.GetFullPath(Path.Combine(projectRoot, folder));
        }
    }
}
