// Exported custom action entry points. Names are exported undecorated through Installo.CustomActions.def.
#include "common.h"

#define INSTALLO_EXPORT(name, call) \
    extern "C" UINT __stdcall name(MSIHANDLE hInstall) { return call(hInstall); }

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
