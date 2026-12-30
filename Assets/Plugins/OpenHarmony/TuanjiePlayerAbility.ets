import window from '@ohos.window';
import { abilityAccessCtrl, AbilityConstant, Permissions, UIAbility, Want } from '@kit.AbilityKit';
import {
  ChartImport,
  HarmonyOSAbilityRegister,
  RecordingGallery,
  REGISTER_GLOBAL_CALL_OBJECT,
  SetToGlobalThis,
  Tuanjie,
  TuanjiePlayer,
  TuanjieLog,
  UNREGISTER_GLOBAL_CALL_OBJECT
} from 'tuanjieLib';
import { BusinessError, deviceInfo } from '@kit.BasicServicesKit';
import { fileIo, fileUri, picker } from '@kit.CoreFileKit';

// Based on OpenHarmonyAppTemplate/entry/src/main/ets/ability/TuanjiePlayerAbility.ets of Tuanjie 1.11.4.
// Compare with that template again when the engine version changes.

const DOWNLOAD_PERMISSION: Permissions = 'ohos.permission.READ_WRITE_DOWNLOAD_DIRECTORY'
// The system rejects the permission on every other device type, such as phones, without showing a dialog.
const DOWNLOAD_PERMISSION_DEVICE_TYPES: string[] = ['2in1', 'tablet']
// MajEnv opens Download/<bundle name> below the same directory.
const DOWNLOAD_ROOT: string = '/storage/Users/currentUser/Download'

export default class TuanjiePlayerAbility extends UIAbility {
  private defaultPageUri: string = "pages/Index"
  private tuanjiePlayer : TuanjiePlayer = TuanjiePlayer.getInstance()
  private chartImport?: ChartImport
  onCreate(want: Want, launchParam: AbilityConstant.LaunchParam): void {
    this.setConfig();
    HarmonyOSAbilityRegister.register();
    this.tuanjiePlayer.onCreate(this.context, want, launchParam);
    REGISTER_GLOBAL_CALL_OBJECT(RecordingGallery.INSTANCE_NAME, new RecordingGallery(this.context));
    this.chartImport = new ChartImport(this.context, () => {
      // The message reaches GameManager.OpenHarmony_OnImportRequested, which then collects the request.
      Tuanjie.TuanjieSendMessage('GameManager', 'OpenHarmony_OnImportRequested', '');
    });
    this.chartImport.receive(want);
    REGISTER_GLOBAL_CALL_OBJECT(ChartImport.INSTANCE_NAME, this.chartImport);
  }

  onDestroy(): void {
    UNREGISTER_GLOBAL_CALL_OBJECT(ChartImport.INSTANCE_NAME);
    UNREGISTER_GLOBAL_CALL_OBJECT(RecordingGallery.INSTANCE_NAME);
    this.tuanjiePlayer.onDestroy();
  }

  onWindowStageCreate(windowStage: window.WindowStage): void {
    // The game content never waits for the access to the Download directory, because the system rejects requests until a
    // page is loaded. The game checks for itself whether the shared directory is writable and otherwise uses its private
    // one, so a new grant takes effect at the next start at the latest.
    windowStage.loadContent(this.defaultPageUri, (err: ESObject, data: ESObject) => {
        if (err.code) {
          TuanjieLog.error('Failed to load the content. Cause: %{public}s', JSON.stringify(err) ?? '');
          return;
        }
        TuanjieLog.info('Succeeded in loading the content. Data: %{public}s', JSON.stringify(data) ?? '');
        this.disableBackGesture(windowStage);
        this.requestDownloadAccess();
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
    this.chartImport?.receive(want);
  }

  setConfig(): void {
    SetToGlobalThis("staticSplashScreenFit", $r('app.integer.StaticSplashScreenFit'));
    SetToGlobalThis("appSplash", $r('app.media.app_splash'));
    SetToGlobalThis("showStaticSplash",$r('app.integer.ShowStaticSplashScreen'));
  }

  // A swipe from the left or right edge would otherwise take a touch away from the game. Never rejects.
  private async disableBackGesture(windowStage: window.WindowStage): Promise<void> {
    try {
      await windowStage.getMainWindowSync().setGestureBackEnabled(false);
      TuanjieLog.info('Back gesture disabled');
    } catch (error) {
      const err: BusinessError = error as BusinessError;
      TuanjieLog.warn('Disabling the back gesture failed. Code: %{public}s, message: %{public}s',
        `${err.code}`, err.message ?? '');
    }
  }

  // Never rejects: every failure is logged, because the game runs without the shared directory.
  private async requestDownloadAccess(): Promise<void> {
    try {
      if (DOWNLOAD_PERMISSION_DEVICE_TYPES.includes(deviceInfo.deviceType)) {
        await this.requestDownloadPermission();
      } else {
        await this.requestDownloadDirectory();
      }
    } catch (error) {
      const err: BusinessError = error as BusinessError;
      TuanjieLog.error('Download directory request failed on device type %{public}s. Code: %{public}s, message: %{public}s',
        deviceInfo.deviceType, `${err.code}`, err.message ?? '');
    }
  }

  private async requestDownloadPermission(): Promise<void> {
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
    if (result.authResults[0] === abilityAccessCtrl.GrantStatus.PERMISSION_GRANTED) {
      TuanjieLog.info('Download directory permission granted, the shared directory is used from the next start at the latest');
    } else if (result.dialogShownResults?.[0]) {
      TuanjieLog.warn('Download directory permission denied by the user, the private directory is used');
    } else {
      TuanjieLog.warn('Download directory permission rejected without asking the user, the private directory is used');
    }
  }

  // The download mode of the picker creates Download/<bundle name> and grants lasting access to it without a permission.
  private async requestDownloadDirectory(): Promise<void> {
    const directory = `${DOWNLOAD_ROOT}/${this.context.applicationInfo.name}`;
    if (this.isWritable(directory)) {
      TuanjieLog.info('Download directory already accessible');
      return;
    }

    const options = new picker.DocumentSaveOptions();
    options.pickerMode = picker.DocumentPickerMode.DOWNLOAD;
    const uris = await new picker.DocumentViewPicker(this.context).save(options);
    if (uris.length === 0) {
      TuanjieLog.warn('Download directory declined by the user, the private directory is used');
      return;
    }

    const grantedDirectory = new fileUri.FileUri(uris[0]).path;
    if (grantedDirectory === directory) {
      TuanjieLog.info('Download directory granted, the shared directory is used from the next start at the latest');
    } else {
      TuanjieLog.error('Download directory granted at the unexpected path %{public}s', grantedDirectory);
    }
  }

  private isWritable(directory: string): boolean {
    try {
      return fileIo.accessSync(directory, fileIo.AccessModeType.READ_WRITE);
    } catch (error) {
      return false;
    }
  }
}
