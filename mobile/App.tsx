import { StyleSheet, Text, View } from "react-native";

/**
 * M0 surface. The mobile client is approve-only and read-heavy by design
 * (`02-SYSTEM-ARCHITECTURE` §4.3, `U-02`); no posting surface exists here.
 */
export default function App() {
  return (
    <View style={styles.container}>
      <Text style={styles.title}>Finvia</Text>
      <Text style={styles.subtitle}>Mobile foundation (M0)</Text>
      <Text style={styles.body}>
        Outstandings, ageing and approvals arrive with the integration milestone. This client never
        becomes a second writer.
      </Text>
    </View>
  );
}

const styles = StyleSheet.create({
  container: {
    flex: 1,
    alignItems: "center",
    justifyContent: "center",
    backgroundColor: "#0B1220",
    paddingHorizontal: 32,
  },
  title: {
    color: "#F8FAFC",
    fontSize: 34,
    fontWeight: "600",
  },
  subtitle: {
    color: "#38BDF8",
    fontSize: 14,
    marginTop: 8,
  },
  body: {
    color: "#94A3B8",
    fontSize: 13,
    lineHeight: 20,
    marginTop: 20,
    textAlign: "center",
  },
});
