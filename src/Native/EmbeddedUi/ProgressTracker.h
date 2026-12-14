// Installo Embedded UI: MSI progress protocol (INSTALLMESSAGE_PROGRESS) as a pure, dependency free class.
//
// Protocol (Microsoft docs, "Parsing Windows Installer Messages"):
//   Reset            [1]=0 [2]=total ticks [3]=0 forward / 1 backward [4]=0 installing / 1 script running ("please wait")
//   ActionInfo       [1]=1 [2]=ticks per ACTIONDATA message [3]=1 if ACTIONDATA messages move the bar, 0 to ignore [2]
//   ProgressReport   [1]=2 [2]=ticks the bar moved
//   ProgressAddition [1]=3 [2]=ticks to add to the expected total
// Nothing is acted on before the first Reset. The total is only an estimate, so the percentage is clamped and, while
// moving forward, never goes backwards inside one Reset epoch.
#pragma once

#include <algorithm>

namespace eui
{

class ProgressTracker
{
public:
    /// Handles one INSTALLMESSAGE_PROGRESS record. Unknown subtypes are ignored.
    void OnProgress(long subtype, long f2, long f3, long f4)
    {
        switch (subtype)
        {
        case 0:
            started_ = true;
            total_ = f2 > 0 ? f2 : 0;
            backward_ = (f3 == 1);
            scriptRunning_ = (f4 == 1);
            position_ = 0;
            ticksPerData_ = 0;
            dataMoves_ = false;
            shown_ = backward_ ? 100.0 : 0.0;
            break;
        case 1:
            if (started_)
            {
                ticksPerData_ = f3 == 1 ? Abs(f2) : 0;
                dataMoves_ = (f3 == 1);
            }
            break;
        case 2:
            if (started_)
            {
                position_ += Abs(f2);
            }
            break;
        case 3:
            if (started_)
            {
                total_ += Abs(f2);
            }
            break;
        default:
            break;
        }
    }

    /// Handles one INSTALLMESSAGE_ACTIONDATA message (moves the bar when the current action asked for it).
    void OnActionData()
    {
        if (started_ && dataMoves_)
        {
            position_ += ticksPerData_;
        }
    }

    bool Started() const { return started_; }
    bool Backward() const { return backward_; }
    /// True while the engine reports that it is generating or running the script and the total is unknown.
    bool ScriptRunning() const { return scriptRunning_; }
    bool HasTotal() const { return started_ && total_ > 0; }

    /// Percentage 0..100 (fraction part included). Forward bars never move backwards within one Reset.
    double Percent()
    {
        if (!HasTotal())
        {
            return shown_;
        }

        const double done = static_cast<double>(std::min(position_, total_)) / static_cast<double>(total_) * 100.0;
        double value = backward_ ? 100.0 - done : done;
        value = std::clamp(value, 0.0, 100.0);
        if (backward_)
        {
            shown_ = std::min(shown_, value);
        }
        else
        {
            shown_ = std::max(shown_, value);
        }

        return shown_;
    }

private:
    static long long Abs(long v) { return v < 0 ? -static_cast<long long>(v) : static_cast<long long>(v); }

    bool started_ = false;
    bool backward_ = false;
    bool scriptRunning_ = false;
    bool dataMoves_ = false;
    long long total_ = 0;
    long long position_ = 0;
    long long ticksPerData_ = 0;
    double shown_ = 0.0;
};

} // namespace eui
