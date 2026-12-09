import { Outlet, Route, Routes } from "react-router-dom";
import { LandingPage } from "./Presentation/Pages/LandingPage";
import { LoginPage } from "./Presentation/Pages/LoginPage";
import { DashboardPage } from "./Presentation/Pages/DashboardPage";
import { ProfilePage } from "./Presentation/Pages/ProfilePage";
import { MigrationPage } from "./Presentation/Pages/MigrationPage";
import { MapPage } from "./Presentation/Pages/MapPage";
import { QueriesPage } from "./Presentation/Pages/QueriesPage";
import { UsersPage } from "./Presentation/Pages/UsersPage";
import { AssignmentPage } from "./Presentation/Pages/AssignmentPage";
import { MonitoringPage } from "./Presentation/Pages/MonitoringPage";
import { PanelPage } from "./Presentation/Pages/PanelPage";
import { AlertaMapPage } from "./Presentation/Pages/AlertaMapPage";
import { LegalPage } from "./Presentation/Pages/LegalPage";
import { AuthProvider } from "./Presentation/Components/AuthProvider";
import { ProtectedRoute } from "./Presentation/Components/ProtectedRoute";

export function App() {
	return (
		<Routes>
			{/* Alerta Cruceña (D24): public map at the root, with its own account session (no water-module session check). */}
			<Route path="/" element={<AlertaMapPage />} />
			<Route path="/feria" element={<AlertaMapPage feriaInicial />} />
			<Route path="/privacidad" element={<LegalPage documento="privacidad" />} />
			<Route path="/condiciones" element={<LegalPage documento="condiciones" />} />
			<Route path="/panel" element={<PanelPage />} />
			{/* Water module (VisorDatosSIG): unchanged, its landing moved from / to /sig. */}
			<Route element={<AuthProvider><Outlet /></AuthProvider>}>
				<Route path="/sig" element={<LandingPage />} />
				<Route path="/login" element={<LoginPage />} />
				<Route path="/dashboard" element={<ProtectedRoute><DashboardPage /></ProtectedRoute>} />
				<Route path="/profile" element={<ProtectedRoute><ProfilePage /></ProtectedRoute>} />
				<Route path="/migration" element={<ProtectedRoute adminOnly><MigrationPage /></ProtectedRoute>} />
				<Route path="/map" element={<ProtectedRoute><MapPage /></ProtectedRoute>} />
				<Route path="/assignments/cuts" element={<ProtectedRoute><AssignmentPage mode="Corte" /></ProtectedRoute>} />
				<Route path="/assignments/reconnections" element={<ProtectedRoute><AssignmentPage mode="Reconexion" /></ProtectedRoute>} />
				<Route path="/monitoring" element={<ProtectedRoute><MonitoringPage /></ProtectedRoute>} />
				<Route path="/queries" element={<ProtectedRoute><QueriesPage /></ProtectedRoute>} />
				<Route path="/admin/users" element={<ProtectedRoute adminOnly><UsersPage /></ProtectedRoute>} />
				<Route path="*" element={<LandingPage />} />
			</Route>
		</Routes>
	);
}
