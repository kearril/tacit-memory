import { useMutation, useQueryClient } from "@tanstack/react-query";
import { ShieldCheck, ShieldOff } from "lucide-react";
import { useState } from "react";
import { type UseFormRegisterReturn, useForm } from "react-hook-form";
import { useStatus } from "../../api/status";
import { type AccessPasswordBody, clearAccessPassword, SESSION_QUERY_KEY, setAccessPassword } from "../../api/session";
import { classifyFailure } from "../../components/command-failure";
import { useDictionary, useSessionStatus } from "../../app/session-context";
import { errorTextOf } from "../../i18n/messages";
import { Alert, AlertDescription, AlertTitle } from "../../components/ui/alert";
import { Badge } from "../../components/ui/badge";
import { Button } from "../../components/ui/button";
import { ConfirmDialog } from "../../components/ui/alert-dialog";
import { Label } from "../../components/ui/label";
import { PasswordInput } from "../../components/ui/password-input";
import { useToast } from "../../components/ui/toast-context";
import { Tooltip, TooltipContent, TooltipTrigger } from "../../components/ui/tooltip";
import { Immediate, Problems, Setting, SettingRow, SettingsGroup, type SettingsForm, SettingsSection } from "./fields";

interface PasswordValues {
  password: string;
  current: string;
}

interface Notice {
  readonly title: string;
  readonly message: string;
}

export function RemoteAccessSection({ form: settings }: { readonly form: SettingsForm }) {
  const dictionary = useDictionary();
  const text = dictionary.settings.access;
  const session = useSessionStatus();
  const queryClient = useQueryClient();
  const showToast = useToast();
  // An extra listener keeps the password from being cleared; the button says so before the service has to refuse.
  const blockingAddress = useStatus().data?.service?.extraListener?.address ?? null;
  const [failure, setFailure] = useState<Notice | null>(null);
  const form = useForm<PasswordValues>({ defaultValues: { password: "", current: "" } });
  const { errors } = form.formState;

  const save = useMutation({
    mutationFn: (values: PasswordValues) => setAccessPassword(bodyFor(values, session.local)),
    onSuccess: (status) => {
      queryClient.setQueryData(SESSION_QUERY_KEY, status);
      form.reset();
      showToast(dictionary.access.saved);
    },
    onError: (error) => {
      // A password too short or a current one that is wrong is the field's own problem, shown beside it.
      const failed = classifyFailure(error);
      if (failed.kind === "failed" && failed.error.error === "PasswordTooShort") {
        form.setError("password", { type: "server", message: failed.error.message });
      } else if (failed.kind === "failed" && failed.error.error === "PasswordWrong") {
        form.setError("current", { type: "server", message: failed.error.message });
      } else {
        setFailure({ title: dictionary.access.saveFailed, message: errorTextOf(failed.error, dictionary) });
      }
    },
  });

  const clear = useMutation({
    mutationFn: clearAccessPassword,
    onSuccess: (status) => {
      queryClient.setQueryData(SESSION_QUERY_KEY, status);
      showToast(dictionary.access.cleared);
    },
    onMutate: () => setFailure(null),
    onError: (error) => setFailure({ title: dictionary.access.clearFailed, message: errorTextOf(error, dictionary) }),
  });

  const onSubmit = (values: PasswordValues) => {
    setFailure(null);
    form.clearErrors();
    save.mutate(values);
  };

  return (
    <SettingsSection section="access">
      <SettingsGroup
        title={text.password}
        aside={
          <>
            <Immediate />
            {session.passwordSet ? (
              <Badge tone="success">
                <ShieldCheck aria-hidden />
                {dictionary.access.stateSet}
              </Badge>
            ) : (
              <Badge>
                <ShieldOff aria-hidden />
                {dictionary.access.stateUnset}
              </Badge>
            )}
          </>
        }
      >
        <form className="grid gap-md" onSubmit={form.handleSubmit(onSubmit)} noValidate>
          {session.local ? null : (
            <PasswordField
              id="access-current-password"
              label={dictionary.access.currentPassword}
              placeholder={dictionary.access.currentPlaceholder}
              autoComplete="current-password"
              registration={form.register("current")}
              error={errors.current?.message}
            />
          )}
          <PasswordField
            id="access-new-password"
            label={dictionary.access.newPassword}
            placeholder={dictionary.access.newPlaceholder}
            autoComplete="new-password"
            registration={form.register("password")}
            error={errors.password?.message}
          />
          <SettingRow
            name={null}
            control={
              <div className="flex flex-wrap gap-sm">
                <Button type="submit" disabled={save.isPending}>
                  {save.isPending
                    ? dictionary.access.saving
                    : session.passwordSet
                      ? dictionary.access.changePassword
                      : dictionary.access.setPassword}
                </Button>
                {session.local && session.passwordSet && blockingAddress !== null ? (
                  // Use aria-disabled + click alert instead of disabled so touch users can still read the block reason.
                  <Tooltip>
                    <TooltipTrigger asChild>
                      <Button
                        type="button"
                        variant="outline"
                        aria-disabled="true"
                        onClick={() =>
                          setFailure({
                            title: dictionary.access.clearFailed,
                            message: dictionary.access.clearBlocked(blockingAddress),
                          })
                        }
                      >
                        {dictionary.access.clearPassword}
                      </Button>
                    </TooltipTrigger>
                    <TooltipContent>{dictionary.access.clearBlocked(blockingAddress)}</TooltipContent>
                  </Tooltip>
                ) : null}
                {session.local && session.passwordSet && blockingAddress === null ? (
                  <ConfirmDialog
                    trigger={
                      <Button type="button" variant="outline" disabled={clear.isPending}>
                        {dictionary.access.clearPassword}
                      </Button>
                    }
                    title={dictionary.access.clearTitle}
                    body={dictionary.access.clearBody}
                    cancel={dictionary.access.cancel}
                    confirm={dictionary.access.clearConfirm}
                    variant="destructive"
                    onConfirm={() => clear.mutate()}
                  />
                ) : null}
              </div>
            }
          />
        </form>

        {failure === null ? null : (
          <Alert tone="danger">
            <AlertTitle>{failure.title}</AlertTitle>
            <AlertDescription>{failure.message}</AlertDescription>
          </Alert>
        )}
      </SettingsGroup>

      <SettingsGroup title={text.listener}>
        <Setting
          form={settings}
          path="server.host"
          text={text.host}
          placeholder={text.hostDefault}
          disabled={!session.passwordSet && (settings.drafts["server.host"] ?? "") === ""}
        >
          {session.passwordSet ? null : <p className="text-xs text-ink-muted">{text.hostNeedsPassword}</p>}
        </Setting>
      </SettingsGroup>
    </SettingsSection>
  );
}

function bodyFor(values: PasswordValues, local: boolean): AccessPasswordBody {
  return local ? { password: values.password } : { password: values.password, current: values.current };
}

interface PasswordFieldProps {
  readonly id: string;
  readonly label: string;
  readonly placeholder: string;
  readonly autoComplete: "current-password" | "new-password";
  readonly registration: UseFormRegisterReturn;
  readonly error: string | undefined;
}

function PasswordField({ id, label, placeholder, autoComplete, registration, error }: PasswordFieldProps) {
  const dictionary = useDictionary();
  const errorId = `${id}-error`;
  return (
    <SettingRow
      name={<Label htmlFor={id}>{label}</Label>}
      control={
        <div className="w-(--tk-size-tile) max-w-full">
          <PasswordInput
            id={id}
            autoComplete={autoComplete}
            placeholder={placeholder}
            showLabel={dictionary.showPassword(label)}
            hideLabel={dictionary.hidePassword(label)}
            aria-invalid={error !== undefined}
            aria-describedby={error === undefined ? undefined : errorId}
            {...registration}
          />
        </div>
      }
    >
      <Problems id={errorId} messages={error === undefined ? [] : [error]} />
    </SettingRow>
  );
}
