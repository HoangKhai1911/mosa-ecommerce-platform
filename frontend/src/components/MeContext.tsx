"use client";
import { createContext, useContext } from "react";
import type { Me } from "@/lib/types";

export const MeContext = createContext<Me | null>(null);

/** The signed-in staff member. Only valid below the dashboard layout. */
export function useStaff(): Me {
  const me = useContext(MeContext);
  if (!me) throw new Error("useStaff must be used inside the dashboard");
  return me;
}
