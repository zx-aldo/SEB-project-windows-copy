using System.Collections.Generic;

namespace SafeExamBrowser.Monitoring.Contracts
{
	public interface IPortScanner
	{
		/// <summary>
		/// Scanning the system for active TCP listeners on forbidden ports.
		/// Returns the list of detected forbidden ports.
		/// </summary>
		IList<int> GetForbiddenActivePorts();
	}
}
