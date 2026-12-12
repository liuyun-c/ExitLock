using System;
using System.Collections.Generic;
using System.Linq;

namespace ExitLock
{
    static partial class Program
    {
        /// <summary>
        /// Part of --logic-selftest: which script tests make up 破坏性验收 1-3 for each core (the built-in
        /// core's 3 is the script's 13), the numbers shown for them, and the order of a run's results.
        /// </summary>
        static void AcceptanceChecks(Action<bool, string> check)
        {
            check(RunnerForm.DisruptiveFor(false).SequenceEqual(new[] { 9, 10, 11 }) && RunnerForm.DisruptiveFor(true).SequenceEqual(new[] { 9, 10, 13 }),
                "disruptive tests: Clash Verge's are 9, 10, 11; the built-in core's 9, 10, 13");
            check(RunnerForm.TestLabel(9) == 1 && RunnerForm.TestLabel(10) == 2 && RunnerForm.TestLabel(11) == 3 && RunnerForm.TestLabel(13) == 3 &&
                  RunnerForm.TestLabel(12) == 9 && RunnerForm.TestLabel(8) == 8,
                "disruptive tests: 13 is shown as 3 like 11; test 12 stays 9 of the regular ones");
            check(RunnerForm.IsDisruptive(13) && RunnerForm.IsDisruptive(11) && !RunnerForm.IsDisruptive(12) && !RunnerForm.IsDisruptive(8) && !RunnerForm.IsDisruptive(14),
                "disruptive tests: 9-11 and 13, nothing else");
            check(RunnerForm.TestName(13).Length > 0 && RunnerForm.TestName(13) != RunnerForm.TestName(11), "disruptive tests: 13 has a name of its own");

            // disruptive.ps1 with the built-in core runs 13 first, then 9 and 10; shown in the order 9, 10, 13.
            const string log = "00:00:01 TEST13 start\n00:01:10 TEST13 PASS coreDown=True code=000 exit=6 startedAgain=True after=68s\n00:01:11 TEST13 restored=True\n" +
                               "00:01:12 TEST9 start\n00:01:20 TEST9 PASS claude=000/28 ipify=000/28 baidu=200/0 baiduTries=1 deadKept=True\n" +
                               "00:02:00 TEST10 start (ExitLock core)\n00:02:10 TEST10 FAIL coreDown=False code=204 exit=0\n" +
                               "00:03:00 RESULT 13 PASS\n00:03:00 RESULT 9 PASS\n00:03:00 RESULT 10 FAIL\n";
            List<TestResult> l = RunnerForm.ParseTests(log);
            check(string.Join(",", l.Select(t => t.Number + t.State)) == "9PASS,10FAIL,13PASS", "disruptive tests: a built-in core run is listed as 9, 10, 13");
            check(l.Last().Detail.Contains("startedAgain=True") && l[1].Detail == "coreDown=False code=204 exit=0", "disruptive tests: each result keeps its detail");
            check(!RunnerForm.ParseTests("TEST 8 PASS x\nTEST 12 PASS y\nTEST13 PASS z").Where(t => !RunnerForm.IsDisruptive(t.Number)).Any(t => t.Number == 13),
                "disruptive tests: 13 is not counted with the regular acceptance");
        }
    }
}
