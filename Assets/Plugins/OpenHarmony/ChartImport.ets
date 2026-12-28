import { common, Want } from '@kit.AbilityKit';
import { promptAction } from '@kit.ArkUI';
import { BusinessError } from '@kit.BasicServicesKit';
import { fileIo, fileUri, picker } from '@kit.CoreFileKit';
import { TuanjieLog } from 'classesLib';

// The parameter and its values are set by the shortcuts in EntryResources~/base/profile/shortcuts_config.json.
const SHORTCUT_PARAMETER: string = 'majdataImport'
const ARCHIVE_SHORTCUT: string = 'archive'
const FOLDER_SHORTCUT: string = 'folder'
const FILE_SCHEME: string = 'file://'

// Copies charts that the user opens in other applications, or picks through a shortcut, to the cache of the application.
// The access to the original ends with the process and works through URIs only, so the game reads the copy and deletes it.
// The game calls the public methods on the UI thread by the names in ChartImportReceiver.cs; keep both files equal.
export class ChartImport {
  static readonly INSTANCE_NAME: string = 'MajdataPlayChartImport'

  private readonly context: common.UIAbilityContext
  private readonly notifyGame: () => void
  private readonly stagingRoot: string
  // Shortcut names and file URIs, oldest first.
  private readonly requests: string[] = []
  private isGameReady: boolean = false
  private state: string = 'idle'
  private path: string = ''

  constructor(context: common.UIAbilityContext, notifyGame: () => void) {
    this.context = context;
    this.notifyGame = notifyGame;
    this.stagingRoot = `${context.cacheDir}/ChartImport`;
    this.clearStaging();
  }

  // Keeps the file or shortcut that started the ability or returned to it. Other starts are ignored.
  receive(want: Want): void {
    const shortcut = want.parameters?.[SHORTCUT_PARAMETER] as string | undefined;
    let request: string | undefined = undefined;
    if (shortcut === ARCHIVE_SHORTCUT || shortcut === FOLDER_SHORTCUT) {
      request = shortcut;
    } else if (want.uri?.startsWith(FILE_SCHEME)) {
      request = want.uri;
    }
    if (request === undefined || this.requests.includes(request)) {
      return;
    }

    this.requests.push(request);
    // A message to a game that is still starting would be lost, but the game asks by itself once it has started.
    if (this.isGameReady) {
      this.notifyGame();
    }
  }

  // Starts the oldest request and returns at once. Returns false when there is none or another one is still pending.
  startNext(): boolean {
    this.isGameReady = true;
    if (this.state === 'pending') {
      return false;
    }
    const request = this.requests.shift();
    if (request === undefined) {
      return false;
    }

    this.state = 'pending';
    this.path = '';
    this.stage(request).then((state: string) => {
      this.state = state;
    });
    return true;
  }

  // Returns 'idle', 'pending', 'ready', 'declined', 'unsupported' or 'failed'.
  getState(): string {
    return this.state;
  }

  // Returns the path of the copy in the state 'ready', otherwise an empty string.
  getPath(): string {
    return this.path;
  }

  // Never rejects, because the state must always leave 'pending'.
  private async stage(request: string): Promise<string> {
    try {
      if (request === FOLDER_SHORTCUT && !canIUse('SystemCapability.FileManagement.UserFileService.FolderSelection')) {
        TuanjieLog.warn('This device cannot select folders');
        promptAction.showToast({ message: 'This device cannot select folders. Import a .zip or .adx archive instead.' });
        return 'unsupported';
      }

      const isShortcut = request === ARCHIVE_SHORTCUT || request === FOLDER_SHORTCUT;
      const uri = isShortcut ? await this.pick(request) : request;
      if (uri === undefined) {
        TuanjieLog.info('No chart was selected');
        return 'declined';
      }

      this.path = request === FOLDER_SHORTCUT ? await this.copyFolder(uri) : await this.copyArchive(uri);
      TuanjieLog.info('Copied a chart for the import');
      return 'ready';
    } catch (error) {
      const err: BusinessError = error as BusinessError;
      TuanjieLog.error('Receiving a chart failed. Code: %{public}s, message: %{public}s', `${err.code}`, err.message ?? '');
      return 'failed';
    }
  }

  // Returns undefined when the user closes the picker.
  private async pick(shortcut: string): Promise<string | undefined> {
    const options = new picker.DocumentSelectOptions();
    options.maxSelectNumber = 1;
    if (shortcut === FOLDER_SHORTCUT) {
      options.selectMode = picker.DocumentSelectMode.FOLDER;
    } else {
      options.fileSuffixFilters = ['.zip,.adx'];
    }
    const uris = await new picker.DocumentViewPicker(this.context).select(options);
    return uris.length === 0 ? undefined : uris[0];
  }

  // Keeps the file name, because the game names a chart without a folder of its own after the archive.
  private async copyArchive(uri: string): Promise<string> {
    const target = `${this.createStagingDirectory()}/${new fileUri.FileUri(uri).name}`;
    const source = await fileIo.open(uri, fileIo.OpenMode.READ_ONLY);
    try {
      await fileIo.copyFile(source.fd, target);
    } finally {
      fileIo.closeSync(source);
    }
    return target;
  }

  private async copyFolder(uri: string): Promise<string> {
    const directory = this.createStagingDirectory();
    // The system creates the folder itself, with its name, inside the existing target directory.
    await fileIo.copy(uri, fileUri.getUriFromPath(directory));
    return `${directory}/${fileIo.listFileSync(directory)[0]}`;
  }

  private createStagingDirectory(): string {
    if (!fileIo.accessSync(this.stagingRoot)) {
      fileIo.mkdirSync(this.stagingRoot);
    }
    return fileIo.mkdtempSync(`${this.stagingRoot}/XXXXXX`);
  }

  // Removes what an earlier process left behind.
  private clearStaging(): void {
    try {
      if (fileIo.accessSync(this.stagingRoot)) {
        fileIo.rmdirSync(this.stagingRoot);
      }
    } catch (error) {
      TuanjieLog.warn('Clearing the import cache failed: %{public}s', (error as BusinessError).message ?? '');
    }
  }
}
