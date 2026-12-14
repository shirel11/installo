// Standalone check of the MSI progress protocol. Build and run:
//   cl /nologo /EHsc /std:c++17 /W4 /WX /I.. selftest\ProgressTrackerTest.cpp && ProgressTrackerTest.exe
#include "../ProgressTracker.h"

#include <cmath>
#include <cstdio>

static int failures = 0;
#define CHECK(c) do { if (!(c)) { std::printf("FAIL line %d: %s\n", __LINE__, #c); failures++; } } while (0)

int main()
{
    using eui::ProgressTracker;
    {
        ProgressTracker t;
        t.OnProgress(2, 50, 0, 0); // before the first Reset: ignored
        CHECK(!t.Started() && t.Percent() == 0.0);
        t.OnProgress(0, 1000, 0, 0);
        CHECK(t.Started() && t.HasTotal() && t.Percent() == 0.0);
        t.OnProgress(2, 250, 0, 0);
        CHECK(std::fabs(t.Percent() - 25.0) < 1e-9);
        t.OnProgress(1, 5, 1, 0); // each ACTIONDATA moves 5 ticks
        for (int i = 0; i < 50; i++) t.OnActionData();
        CHECK(std::fabs(t.Percent() - 50.0) < 1e-9);
        t.OnProgress(1, 5, 0, 0); // ignore field 2
        t.OnActionData();
        CHECK(std::fabs(t.Percent() - 50.0) < 1e-9);
        t.OnProgress(3, 1000, 0, 0); // total grows to 2000: never moves backwards
        CHECK(t.Percent() >= 50.0);
        t.OnProgress(2, 5000, 0, 0); // overshoot clamps
        CHECK(t.Percent() == 100.0);
    }
    {
        ProgressTracker t; // rollback: backward bar from 100 down to 0
        t.OnProgress(0, 200, 1, 0);
        CHECK(t.Backward() && t.Percent() == 100.0);
        t.OnProgress(2, 50, 0, 0);
        CHECK(std::fabs(t.Percent() - 75.0) < 1e-9);
        t.OnProgress(2, 150, 0, 0);
        CHECK(t.Percent() == 0.0);
    }
    {
        ProgressTracker t; // script running flag and zero total
        t.OnProgress(0, 0, 0, 1);
        CHECK(t.ScriptRunning() && !t.HasTotal());
    }
    std::printf(failures ? "FAILED\n" : "ok\n");
    return failures ? 1 : 0;
}
