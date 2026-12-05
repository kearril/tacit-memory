import { cn } from "cn";
import appIcon from "../assets/app-icon.png";

function AppIcon({ className }: { readonly className?: string }) {
  return <img src={appIcon} alt="" className={cn("size-(--tk-size-control) shrink-0", className)} />;
}

export { AppIcon };
