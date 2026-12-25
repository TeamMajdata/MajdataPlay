import window from '@ohos.window';
import { abilityAccessCtrl, AbilityConstant, Permissions, UIAbility, Want } from '@kit.AbilityKit';
import { HarmonyOSAbilityRegister, SetToGlobalThis, TuanjiePlayer, TuanjieLog } from 'tuanjieLib';
import { BusinessError } from '@kit.BasicServicesKit';

// Based on OpenHarmonyAppTemplate/entry/src/main/ets/ability/TuanjiePlayerAbility.ets of Tuanjie 1.11.4.
// Compare with that template again when the engine version changes.

const DOWNLOAD_PERMISSION: Permissions = 'ohos.permission.READ_WRITE_DOWNLOAD_DIRECTORY'

export default class TuanjiePlayerAbility extends UIAbility {
  private defaultPageUri: string = "pages/Index"
  private tuanjiePlayer : TuanjiePlayer = TuanjiePlayer.getInstance()
  onCreate(want: Want, launchParam: AbilityConstant.LaunchParam): void {
    this.setConfig();
    HarmonyOSAbilityRegister.register();
    this.tuanjiePlayer.onCreate(this.context, want, launchParam);
  }

  onDestroy(): void {
    this.tuanjiePlayer.onDestroy();
  }

  onWindowStageCreate(windowStage: window.WindowStage): void {
    // The game content never waits for the permission: the system rejects permission requests until a page is loaded,
    // and phones do not offer the Download directory permission at all. The game checks for itself whether the shared
    // directory is writable and otherwise uses its private one, so a new grant takes effect at the next start.
    windowStage.loadContent(this.defaultPageUri, (err: ESObject, data: ESObject) => {
        if (err.code) {
          TuanjieLog.error('Failed to load the content. Cause: %{public}s', JSON.stringify(err) ?? '');
          return;
        }
        TuanjieLog.info('Succeeded in loading the content. Data: %{public}s', JSON.stringify(data) ?? '');
        this.requestDownloadPermission();
      });
    this.tuanjiePlayer.onWindowStageCreate(windowStage)
  }

  onWindowStageWillDestroy(): void {
    this.tuanjiePlayer.onWindowStageWillDestroy();
  }

  onWindowStageDestroy(): void {
    this.tuanjiePlayer.onWindowStageDestroy()
  }

  onForeground(): void {
    this.tuanjiePlayer.onForeground()
  }

  onBackground(): void {
    this.tuanjiePlayer.onBackground()
  }

  onNewWant(want: Want, launchParam: AbilityConstant.LaunchParam): void {
    this.tuanjiePlayer.onNewWant(want,launchParam)
  }

  setConfig(): void {
    SetToGlobalThis("staticSplashScreenFit", $r('app.integer.StaticSplashScreenFit'));
    SetToGlobalThis("appSplash", $r('app.media.app_splash'));
    SetToGlobalThis("showStaticSplash",$r('app.integer.ShowStaticSplashScreen'));
  }

  // Never rejects: every failure is logged, because the game runs without the permission.
  private async requestDownloadPermission(): Promise<void> {
    try {
      const atManager = abilityAccessCtrl.createAtManager();
      const grantStatus = atManager.verifyAccessTokenSync(
        this.context.applicationInfo.accessTokenId,
        DOWNLOAD_PERMISSION
      );
      if (grantStatus === abilityAccessCtrl.GrantStatus.PERMISSION_GRANTED) {
        TuanjieLog.info('Download directory permission already granted');
        return;
      }

      const result = await atManager.requestPermissionsFromUser(this.context, [DOWNLOAD_PERMISSION]);
      const granted = result.authResults[0] === abilityAccessCtrl.GrantStatus.PERMISSION_GRANTED;
      if (granted) {
        TuanjieLog.info('Download directory permission granted, the shared directory is used from the next start');
      } else {
        TuanjieLog.warn('Download directory permission denied, the private directory is used');
      }
    } catch (error) {
      const err: BusinessError = error as BusinessError;
      TuanjieLog.error('Download directory permission request failed. Code: %{public}s, message: %{public}s',
        `${err.code}`, err.message ?? '');
    }
  }
}
