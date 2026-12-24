import type { NamedColor } from 'quasar';
import { PlexSubscriptionStatus } from '@dto';

export interface IPlexSubscriptionChip {
	value: string;
	color: NamedColor;
	cy: string;
}

export function usePlexSubscriptionDisplay() {
	const { t } = useI18n();

	function getSubscriptionPassChip(status: PlexSubscriptionStatus): IPlexSubscriptionChip {
		switch (status) {
			case PlexSubscriptionStatus.PlexPass:
				return { value: t('components.account-subscription.pass.plex-pass'), color: 'amber', cy: 'plex-pass' };
			case PlexSubscriptionStatus.RemoteWatchPass:
				return { value: t('components.account-subscription.pass.remote-watch-pass'), color: 'info', cy: 'remote-watch-pass' };
			case PlexSubscriptionStatus.None:
				return { value: t('components.account-subscription.pass.none'), color: 'grey', cy: 'none' };
			default:
				return { value: t('components.account-subscription.pass.unknown'), color: 'grey', cy: 'unknown' };
		}
	}

	return {
		getSubscriptionPassChip,
	};
}
