// Exported custom action entry points. Names are exported undecorated through Installo.CustomActions.def.
#include "common.h"
#include "managed.h"

#define INSTALLO_EXPORT(name, call) \
    extern "C" UINT __stdcall name(MSIHANDLE hInstall) { return installo::internal::GuardEntry(hInstall, call); }

INSTALLO_EXPORT(Installo_FirewallSchedule, installo::firewall::Schedule)
INSTALLO_EXPORT(Installo_FirewallExecute, installo::firewall::Execute)
INSTALLO_EXPORT(Installo_FirewallRollback, installo::firewall::Rollback)

INSTALLO_EXPORT(Installo_ServiceRightSchedule, installo::serviceright::Schedule)
INSTALLO_EXPORT(Installo_ServiceRightExecute, installo::serviceright::Execute)
INSTALLO_EXPORT(Installo_ServiceRightRollback, installo::serviceright::Rollback)

INSTALLO_EXPORT(Installo_UrlAclSchedule, installo::urlacl::Schedule)
INSTALLO_EXPORT(Installo_UrlAclExecute, installo::urlacl::Execute)
INSTALLO_EXPORT(Installo_UrlAclRollback, installo::urlacl::Rollback)

INSTALLO_EXPORT(Installo_ScheduledTaskSchedule, installo::scheduledtask::Schedule)
INSTALLO_EXPORT(Installo_ScheduledTaskExecute, installo::scheduledtask::Execute)
INSTALLO_EXPORT(Installo_ScheduledTaskRollback, installo::scheduledtask::Rollback)

INSTALLO_EXPORT(Installo_JsonEditSchedule, installo::jsonedit::Schedule)
INSTALLO_EXPORT(Installo_JsonEditExecute, installo::jsonedit::Execute)
INSTALLO_EXPORT(Installo_JsonEditRollback, installo::jsonedit::Rollback)

INSTALLO_EXPORT(Installo_XmlEditSchedule, installo::xmledit::Schedule)
INSTALLO_EXPORT(Installo_XmlEditExecute, installo::xmledit::Execute)
INSTALLO_EXPORT(Installo_XmlEditRollback, installo::xmledit::Rollback)

INSTALLO_EXPORT(Installo_CertificateSchedule, installo::certificate::Schedule)
INSTALLO_EXPORT(Installo_CertificateExecute, installo::certificate::Execute)
INSTALLO_EXPORT(Installo_CertificateRollback, installo::certificate::Rollback)

INSTALLO_EXPORT(Installo_UserCertificateSchedule, installo::usercertificate::Schedule)
INSTALLO_EXPORT(Installo_UserCertificateExecute, installo::usercertificate::Execute)
INSTALLO_EXPORT(Installo_UserCertificateRollback, installo::usercertificate::Rollback)
INSTALLO_EXPORT(Installo_UserCertificateCommit, installo::usercertificate::Commit)
INSTALLO_EXPORT(Installo_IisSchedule, installo::iis::Schedule)
INSTALLO_EXPORT(Installo_IisExecute, installo::iis::Execute)
INSTALLO_EXPORT(Installo_IisRollback, installo::iis::Rollback)

INSTALLO_EXPORT(Installo_SqlSchedule, installo::sql::Schedule)
INSTALLO_EXPORT(Installo_SqlExecute, installo::sql::Execute)
INSTALLO_EXPORT(Installo_SqlRollback, installo::sql::Rollback)
INSTALLO_EXPORT(Installo_SqlRemoveSchedule, installo::sqlremove::Schedule)
INSTALLO_EXPORT(Installo_SqlRemoveExecute, installo::sqlremove::Execute)
INSTALLO_EXPORT(Installo_SqlRemoveRollback, installo::sqlremove::Rollback)

INSTALLO_EXPORT(Installo_DriverSchedule, installo::driver::Schedule)
INSTALLO_EXPORT(Installo_DriverExecute, installo::driver::Execute)
INSTALLO_EXPORT(Installo_DriverRollback, installo::driver::Rollback)

INSTALLO_EXPORT(Installo_InheritInstallDir, installo::installdir::Inherit)

INSTALLO_EXPORT(Installo_Commit, installo::Commit)
INSTALLO_EXPORT(Installo_Checks, installo::RunChecks)
INSTALLO_EXPORT(Installo_StepBeforeSchedule, installo::steps::ScheduleBefore)
INSTALLO_EXPORT(Installo_StepAfterSchedule, installo::steps::ScheduleAfter)
INSTALLO_EXPORT(Installo_StepEndSchedule, installo::steps::ScheduleEnd)
INSTALLO_EXPORT(Installo_StepExecute, installo::steps::Execute)
INSTALLO_EXPORT(Installo_StepRollback, installo::steps::Rollback)
INSTALLO_EXPORT(Installo_ScriptSchedule, installo::scripts::Schedule)
INSTALLO_EXPORT(Installo_ScriptExecute, installo::scripts::Execute)
INSTALLO_EXPORT(Installo_SettingsExecute, installo::pinned::Execute)
INSTALLO_EXPORT(Installo_SettingsRollback, installo::pinned::Rollback)

// .NET custom actions: one numbered entry point per immediate action (it finds its row in InstalloManagedAction by export name), the scheduler
// that passes deferred actions to the install script, and the deferred runner.
INSTALLO_EXPORT(Installo_Managed01, installo::managed::Immediate<1>)
INSTALLO_EXPORT(Installo_Managed02, installo::managed::Immediate<2>)
INSTALLO_EXPORT(Installo_Managed03, installo::managed::Immediate<3>)
INSTALLO_EXPORT(Installo_Managed04, installo::managed::Immediate<4>)
INSTALLO_EXPORT(Installo_Managed05, installo::managed::Immediate<5>)
INSTALLO_EXPORT(Installo_Managed06, installo::managed::Immediate<6>)
INSTALLO_EXPORT(Installo_Managed07, installo::managed::Immediate<7>)
INSTALLO_EXPORT(Installo_Managed08, installo::managed::Immediate<8>)
INSTALLO_EXPORT(Installo_Managed09, installo::managed::Immediate<9>)
INSTALLO_EXPORT(Installo_Managed10, installo::managed::Immediate<10>)
INSTALLO_EXPORT(Installo_Managed11, installo::managed::Immediate<11>)
INSTALLO_EXPORT(Installo_Managed12, installo::managed::Immediate<12>)
INSTALLO_EXPORT(Installo_Managed13, installo::managed::Immediate<13>)
INSTALLO_EXPORT(Installo_Managed14, installo::managed::Immediate<14>)
INSTALLO_EXPORT(Installo_Managed15, installo::managed::Immediate<15>)
INSTALLO_EXPORT(Installo_Managed16, installo::managed::Immediate<16>)
INSTALLO_EXPORT(Installo_Managed17, installo::managed::Immediate<17>)
INSTALLO_EXPORT(Installo_Managed18, installo::managed::Immediate<18>)
INSTALLO_EXPORT(Installo_Managed19, installo::managed::Immediate<19>)
INSTALLO_EXPORT(Installo_Managed20, installo::managed::Immediate<20>)
INSTALLO_EXPORT(Installo_Managed21, installo::managed::Immediate<21>)
INSTALLO_EXPORT(Installo_Managed22, installo::managed::Immediate<22>)
INSTALLO_EXPORT(Installo_Managed23, installo::managed::Immediate<23>)
INSTALLO_EXPORT(Installo_Managed24, installo::managed::Immediate<24>)
INSTALLO_EXPORT(Installo_Managed25, installo::managed::Immediate<25>)
INSTALLO_EXPORT(Installo_Managed26, installo::managed::Immediate<26>)
INSTALLO_EXPORT(Installo_Managed27, installo::managed::Immediate<27>)
INSTALLO_EXPORT(Installo_Managed28, installo::managed::Immediate<28>)
INSTALLO_EXPORT(Installo_Managed29, installo::managed::Immediate<29>)
INSTALLO_EXPORT(Installo_Managed30, installo::managed::Immediate<30>)
INSTALLO_EXPORT(Installo_Managed31, installo::managed::Immediate<31>)
INSTALLO_EXPORT(Installo_Managed32, installo::managed::Immediate<32>)
INSTALLO_EXPORT(Installo_ManagedSchedule, installo::managed::Schedule)
INSTALLO_EXPORT(Installo_ManagedDeferred, installo::managed::RunDeferred)
