<template>
	<QCardDialog
		:name="DialogType.AccountTokenValidateDialog"
		persistent
		width="700px"
		cy="auth-token-validation-dialog">
		<template #title>
			{{ $t('components.account-token-validate-dialog.title') }}
		</template>
		<template #top-row>
			<QSubHeader
				v-if="accountDialogStore.isValidated"
				class="ph-no-capture">
				{{ $t('components.account-token-validate-dialog.sub-header') }}
			</QSubHeader>
		</template>
		<template #default>
			<div>
				<AccountDetailsTable
					v-if="accountDialogStore.isValidated"
					cy="auth-token-validation-dialog-details-table" />

				<QAlert
					v-else
					cy="auth-token-validation-dialog-invalid-token-alert"
					type="error">
					{{
						accountDialogStore.isAuthTokenMode
							? $t('components.account-token-validate-dialog.invalid-token')
							: $t('components.account-token-validate-dialog.invalid-credentials')
					}}
				</QAlert>
			</div>
		</template>
		<template #actions="{ close }">
			<QRow justify="end">
				<!--	Hide	-->
				<QCol cols="auto">
					<HideButton
						cy="auth-token-validation-dialog-hide-button"
						@click="close" />
				</QCol>
			</QRow>
		</template>
	</QCardDialog>
</template>

<script setup lang="ts">
import { DialogType } from '@enums';
import { useAccountDialogStore } from '@store';

const accountDialogStore = useAccountDialogStore();
</script>
