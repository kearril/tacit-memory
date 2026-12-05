import { useDictionary } from "../../app/session-context";
import {
  ReadOnlySetting,
  RestoreGroupButton,
  Setting,
  SettingsGroup,
  type SettingsForm,
  SettingsSection,
} from "./fields";
import { CONSOLIDATION, CONSOLIDATION_PATHS, differedCount, effective, inputIdOf, textOf } from "./form";
import { SecretField } from "./SecretField";

export function MachineSection({ form }: { readonly form: SettingsForm }) {
  const dictionary = useDictionary();
  const text = dictionary.settings.machine;

  return (
    <SettingsSection section="machine">
      <Setting form={form} path="machine.name" text={text.fields.name} />
      <Setting
        form={form}
        path="machine.description"
        text={text.fields.description}
        placeholder={text.descriptionDefault}
        wide
      />
    </SettingsSection>
  );
}

export function ConsolidationSection({ form }: { readonly form: SettingsForm }) {
  const dictionary = useDictionary();
  const text = dictionary.settings.consolidation;
  const groupDiffers = differedCount(form.view, form.drafts, CONSOLIDATION_PATHS) >= 2;

  return (
    <SettingsSection
      section="consolidation"
      action={
        groupDiffers ? (
          <RestoreGroupButton
            group={dictionary.settings.sections.consolidation}
            focusId={inputIdOf(CONSOLIDATION_PATHS[0])}
            onClick={() => form.restoreMany(CONSOLIDATION_PATHS)}
          />
        ) : null
      }
    >
      <SettingsGroup>
        {CONSOLIDATION.map((key) => (
          <Setting key={key} form={form} path={`consolidation.${key}`} text={text.fields[key]} />
        ))}
      </SettingsGroup>
    </SettingsSection>
  );
}

export function BackupSection({ form }: { readonly form: SettingsForm }) {
  const dictionary = useDictionary();
  const text = dictionary.settings.backup;

  return (
    <SettingsSection section="backup">
      <SettingsGroup title={text.local}>
        <Setting form={form} path="backup.keep" text={text.fields.keep} />
      </SettingsGroup>
      <SettingsGroup title={text.cloud}>
        <Setting form={form} path="backup.webdav.url" text={text.fields.url} placeholder={text.urlDefault} wide />
        <Setting
          form={form}
          path="backup.webdav.username"
          text={text.fields.username}
          placeholder={text.usernameDefault}
        />
        <SecretField form={form} path="backup.webdav.password" text={text.fields.password} />
        <Setting form={form} path="backup.webdav.file" text={text.fields.file} placeholder={text.fileDefault} />
      </SettingsGroup>
    </SettingsSection>
  );
}

export function SyncSection({ form }: { readonly form: SettingsForm }) {
  const dictionary = useDictionary();
  const text = dictionary.settings.sync;

  return (
    <SettingsSection section="sync">
      <SettingsGroup>
        <Setting form={form} path="sync.remote" text={text.fields.remote} placeholder={text.remoteDefault} wide />
        <Setting form={form} path="sync.pullMinutes" text={text.fields.pullMinutes} />
      </SettingsGroup>
    </SettingsSection>
  );
}

export function AdvancedSection({ form }: { readonly form: SettingsForm }) {
  const dictionary = useDictionary();
  const text = dictionary.settings.advanced;
  const language = textOf(effective(form.view, "file", "language"));

  return (
    <SettingsSection section="advanced">
      <SettingsGroup>
        <Setting form={form} path="server.port" text={text.fields.port} />
        <Setting form={form} path="limits.brief" text={text.fields.brief} />
        <Setting form={form} path="limits.page.minAliases" text={text.fields.minAliases} />
      </SettingsGroup>
      <SettingsGroup title={text.fileOnly}>
        <ReadOnlySetting
          form={form}
          path="memory.path"
          text={text.fields.memoryPath}
          value={textOf(effective(form.view, "file", "memory.path"))}
        />
        <ReadOnlySetting
          form={form}
          path="language"
          text={text.fields.language}
          value={text.languages[language] ?? language}
        />
      </SettingsGroup>
    </SettingsSection>
  );
}
