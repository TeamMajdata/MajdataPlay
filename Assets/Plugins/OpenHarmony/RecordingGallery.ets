import { common } from '@kit.AbilityKit';
import { BusinessError } from '@kit.BasicServicesKit';
import { fileIo, fileUri } from '@kit.CoreFileKit';
import { photoAccessHelper } from '@kit.MediaLibraryKit';
import { TuanjieLog } from 'classesLib';

// Copies finished recordings to the gallery, which shows them in the album that carries the name of the application.
// The game calls the public methods on the UI thread by the names in RecordingGallery.cs; keep both files equal.
export class RecordingGallery {
  static readonly INSTANCE_NAME: string = 'MajdataPlayRecordingGallery'

  private readonly context: common.UIAbilityContext
  private state: string = 'idle'

  constructor(context: common.UIAbilityContext) {
    this.context = context;
  }

  // Asks the user to save a video and returns at once. Returns false while another video is being saved.
  startSave(path: string, title: string, extension: string): boolean {
    if (this.state === 'pending') {
      return false;
    }
    this.state = 'pending';
    this.save(path, title, extension).then((state: string) => {
      this.state = state;
    });
    return true;
  }

  // Returns 'idle', 'pending', 'saved', 'declined' or 'failed'.
  getState(): string {
    return this.state;
  }

  // Never rejects, because the state must always leave 'pending'.
  private async save(path: string, title: string, extension: string): Promise<string> {
    let source: fileIo.File | undefined = undefined;
    let target: fileIo.File | undefined = undefined;
    try {
      const config: photoAccessHelper.PhotoCreationConfig = {
        title: title,
        fileNameExtension: extension,
        photoType: photoAccessHelper.PhotoType.VIDEO
      };
      // The system asks the user every time. Saving without a question needs a permission that Huawei must approve.
      const uris = await photoAccessHelper.getPhotoAccessHelper(this.context)
        .showAssetsCreationDialog([fileUri.getUriFromPath(path)], [config]);
      if (uris.length === 0) {
        TuanjieLog.warn('Saving the recording to the gallery was declined');
        return 'declined';
      }

      // An invalid title or extension yields a negative number instead of a URI, which cannot be opened.
      target = await fileIo.open(uris[0], fileIo.OpenMode.WRITE_ONLY);
      source = await fileIo.open(path, fileIo.OpenMode.READ_ONLY);
      await fileIo.copyFile(source.fd, target.fd);
      TuanjieLog.info('Saved the recording to the gallery');
      return 'saved';
    } catch (error) {
      const err: BusinessError = error as BusinessError;
      TuanjieLog.error('Saving the recording to the gallery failed. Code: %{public}s, message: %{public}s',
        `${err.code}`, err.message ?? '');
      return 'failed';
    } finally {
      this.close(source);
      this.close(target);
    }
  }

  private close(file: fileIo.File | undefined): void {
    if (file === undefined) {
      return;
    }
    try {
      fileIo.closeSync(file);
    } catch (error) {
      TuanjieLog.warn('Closing a recording failed: %{public}s', (error as BusinessError).message ?? '');
    }
  }
}
