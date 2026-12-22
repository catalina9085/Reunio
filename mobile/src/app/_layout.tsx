import { useEffect, useState } from "react";
import { StyleSheet, View } from "react-native";
import { Stack } from "expo-router";
import { StatusBar } from "expo-status-bar";
import { useTranslation } from "react-i18next";

import { Button } from "../components/Button";
import { ErrorState } from "../components/EmptyState";
import { LoadingView } from "../components/LoadingView";
import { colors, spacing } from "../constants/theme";
import { AuthProvider, useAuth } from "../context/AuthContext";
import { NotificationsProvider } from "../context/NotificationsContext";
import { PostSyncProvider } from "../context/PostSyncContext";
import { PublishDraftProvider } from "../context/PublishDraftContext";
import { ReportsProvider } from "../context/ReportsContext";
import { ToastProvider } from "../context/ToastContext";
import { initI18n } from "../i18n";

function RootNavigator() {
    const { t } = useTranslation();
    const { user, isLoading, isLoadingProfile, profileError, retryProfileLoad, signOut } =
        useAuth();

    if (isLoading) {
        return (
            <LoadingView
                title="Reunio"
                message={
                    isLoadingProfile ? t("app.loadingProfile") : t("app.restoringSession")
                }
            />
        );
    }

    if (profileError) {
        return (
            <View style={styles.profileError}>
                <ErrorState
                    message={profileError}
                    onRetry={() => void retryProfileLoad()}
                />
                <Button
                    title={t("account.logout")}
                    variant="danger"
                    icon="log-out-outline"
                    onPress={() => void signOut()}
                    style={styles.profileErrorSignOut}
                />
            </View>
        );
    }

    const signedIn = !!user;

    return (
        <Stack
            screenOptions={{
                headerShown: false,
                contentStyle: { backgroundColor: colors.background },
            }}
        >
            <Stack.Protected guard={!signedIn}>
                <Stack.Screen name="sign-in" />
            </Stack.Protected>

            <Stack.Protected guard={signedIn}>
                <Stack.Screen name="(tabs)" />
                <Stack.Screen name="report/[id]/index" />
                <Stack.Screen name="report/[id]/edit" />
                <Stack.Screen name="organization/[id]" />
                <Stack.Screen name="new-report/form" />
                <Stack.Screen name="new-report/results" />
                <Stack.Screen
                    name="new-report/success"
                    options={{ gestureEnabled: false }}
                />
                <Stack.Screen name="profile/my-reports" />
                <Stack.Screen name="profile/saved" />
                <Stack.Screen name="profile/settings" />
                <Stack.Screen name="profile/privacy" />
                <Stack.Screen name="profile/edit" />
            </Stack.Protected>
        </Stack>
    );
}

export default function RootLayout() {
    // Nothing that uses translations is rendered until i18n knows the language
    // (saved preference, else device language, else English), so there is no flash of the wrong language.
    const [i18nReady, setI18nReady] = useState(false);

    useEffect(() => {
        let cancelled = false;

        initI18n()
            .catch(() => undefined)
            .finally(() => {
                if (!cancelled) setI18nReady(true);
            });

        return () => {
            cancelled = true;
        };
    }, []);

    if (!i18nReady) {
        return <View style={{ flex: 1, backgroundColor: colors.background }} />;
    }

    return (
        <AuthProvider>
            <ReportsProvider>
                <PostSyncProvider>
                    <NotificationsProvider>
                        <PublishDraftProvider>
                            <ToastProvider>
                                <StatusBar style="dark" />
                                <RootNavigator />
                            </ToastProvider>
                        </PublishDraftProvider>
                    </NotificationsProvider>
                </PostSyncProvider>
            </ReportsProvider>
        </AuthProvider>
    );
}

const styles = StyleSheet.create({
    profileError: {
        flex: 1,
        justifyContent: "center",
        backgroundColor: colors.background,
        paddingHorizontal: spacing.lg,
    },
    profileErrorSignOut: {
        marginHorizontal: spacing.xl,
        marginBottom: spacing.xxl,
    },
});
