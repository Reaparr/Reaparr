import { type FolderPathDTO, FolderPathHealth } from '@dto';

export function folderHealthReason(folder: FolderPathDTO, t: (key: string) => string): string {
	switch (folder.health) {
		case FolderPathHealth.Writable:
			return t('components.folder-health.writable');
		case FolderPathHealth.Missing:
			return t('components.folder-health.missing');
		case FolderPathHealth.Invalid:
			return t('components.folder-health.invalid');
		case FolderPathHealth.NotDirectory:
			return t('components.folder-health.not-directory');
		case FolderPathHealth.NotWritable:
			return t('components.folder-health.not-writable');
		case FolderPathHealth.Unavailable:
			return t('components.folder-health.unavailable');
		default:
			return folder.healthReason || (folder.isValid ? t('general.alerts.valid-directory') : t('general.alerts.invalid-directory'));
	}
}
