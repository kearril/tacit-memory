import { createContext, useContext } from "react";

type ShowToast = (message: string) => void;

export const ToastContext = createContext<ShowToast | undefined>(undefined);

export function useToast(): ShowToast {
  const show = useContext(ToastContext);
  if (show === undefined) {
    throw new Error("A toast is shown only below the toaster.");
  }
  return show;
}
